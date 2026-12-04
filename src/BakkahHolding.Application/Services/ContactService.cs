using Microsoft.EntityFrameworkCore;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Application.Services.SettingsCms;
using BakkahHolding.Domain.Entities;

namespace BakkahHolding.Application.Services;

public class ContactService : IContactService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly IEmailService _emailService;
    private readonly IAuditLogService _auditLog;
    private readonly ISiteSettings? _siteSettings;

    public ContactService(IUnitOfWork unitOfWork, IEmailService emailService, IAuditLogService auditLog, ISiteSettings? siteSettings = null)
    {
        _unitOfWork = unitOfWork;
        _emailService = emailService;
        _auditLog = auditLog;
        _siteSettings = siteSettings;
    }

    public async Task<Contact> SubmitContactAsync(Contact contact)
    {
        if (string.IsNullOrWhiteSpace(contact.Name))
            throw new ArgumentException("Name is required.", nameof(contact));
        if (string.IsNullOrWhiteSpace(contact.Email))
            throw new ArgumentException("Email is required.", nameof(contact));
        if (string.IsNullOrWhiteSpace(contact.Message))
            throw new ArgumentException("Message is required.", nameof(contact));

        contact.CreatedAt = DateTime.UtcNow;
        await _unitOfWork.Contacts.AddAsync(contact);
        await _unitOfWork.SaveChangesAsync();
        return contact;
    }

    public async Task<IEnumerable<Contact>> GetAllContactsAsync()
    {
        return await _unitOfWork.Contacts.Query()
            .OrderByDescending(c => c.CreatedAt)
            .ToListAsync();
    }

    public async Task<Contact?> GetContactByIdAsync(int id)
    {
        return await _unitOfWork.Contacts.GetByIdAsync(id);
    }

    public async Task MarkAsReadAsync(int id)
    {
        var contact = await _unitOfWork.Contacts.GetByIdAsync(id);
        if (contact != null)
        {
            contact.IsRead = true;
            await _unitOfWork.Contacts.UpdateAsync(contact);
            await _unitOfWork.SaveChangesAsync();
        }
    }

    public async Task<ContactsPageResult> GetContactsAsync(string? search, bool? isRead, int page, int pageSize)
    {
        var query = _unitOfWork.Contacts.Query();

        if (!string.IsNullOrWhiteSpace(search))
        {
            query = query.Where(c => c.Name.Contains(search) || c.Email.Contains(search) || c.Subject.Contains(search));
        }

        if (isRead.HasValue)
        {
            query = query.Where(c => c.IsRead == isRead.Value);
        }

        var totalItems = await query.CountAsync();
        var totalPages = (int)Math.Ceiling(totalItems / (double)pageSize);

        var contacts = await query
            .OrderByDescending(c => c.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        var unreadCount = await _unitOfWork.Contacts.CountAsync(c => !c.IsRead);

        return new ContactsPageResult
        {
            Contacts = contacts,
            TotalItems = totalItems,
            TotalPages = totalPages,
            UnreadCount = unreadCount
        };
    }

    public async Task<Contact?> GetContactDetailsAsync(int id)
    {
        var contact = await _unitOfWork.Contacts.Query()
            .Include(c => c.Replies.OrderBy(r => r.MessageDate))
            .FirstOrDefaultAsync(c => c.Id == id);
        if (contact == null)
        {
            return null;
        }

        if (!contact.IsRead)
        {
            contact.IsRead = true;
            await _unitOfWork.Contacts.UpdateAsync(contact);
            await _unitOfWork.SaveChangesAsync();
        }

        return contact;
    }

    public async Task MarkAsUnreadAsync(int id)
    {
        var contact = await _unitOfWork.Contacts.GetByIdAsync(id);
        if (contact != null)
        {
            contact.IsRead = false;
            await _unitOfWork.Contacts.UpdateAsync(contact);
            await _unitOfWork.SaveChangesAsync();
        }
    }

    public async Task<ReplyResult> ReplyAsync(int id, string replyMessage, string? repliedByUserId, string repliedByName)
    {
        var contact = await _unitOfWork.Contacts.GetByIdAsync(id);
        if (contact == null)
        {
            return new ReplyResult { ContactFound = false };
        }

        if (string.IsNullOrWhiteSpace(replyMessage))
        {
            return new ReplyResult
            {
                ContactFound = true,
                Success = false,
                ErrorMessage = "flash.contact.reply.empty"
            };
        }

        if (!await _emailService.IsSmtpConfiguredAsync())
        {
            return new ReplyResult
            {
                ContactFound = true,
                Success = false,
                ErrorMessage = "flash.smtp.is.not.configured.please.configure.email.settings.first"
            };
        }

        var fromEmail = await _emailService.GetFromEmailAsync() ?? string.Empty;

        // The [Ref #C<id>] tag and the Message-ID both let the inbox sync attach the visitor's
        // answer to this conversation (see ContactInboxService).
        var subject = $"Re: {(string.IsNullOrWhiteSpace(contact.Subject) ? EmailBrandView.From(_siteSettings).T("Your message to ", "আপনার বার্তা: ") + EmailBrandView.From(_siteSettings).Name : contact.Subject)} {ContactThreading.SubjectTag(contact.Id)}";
        var messageId = ContactThreading.NewMessageId(contact.Id, fromEmail);
        var references = await _unitOfWork.ContactReplies.Query()
            .Where(r => r.ContactId == contact.Id && r.EmailMessageId != null)
            .OrderBy(r => r.MessageDate)
            .Select(r => r.EmailMessageId!)
            .ToListAsync();

        // Visitor-supplied Name must be HTML-encoded before being embedded in the reply email body.
        var encodedName = System.Net.WebUtility.HtmlEncode(contact.Name);
        var body = BuildReplyHtml(encodedName, replyMessage);

        var sent = await _emailService.SendThreadedEmailAsync(contact.Email, subject, body, messageId, references.TakeLast(20).ToList());

        if (sent)
        {
            await _unitOfWork.ContactReplies.AddAsync(new ContactReply
            {
                ContactId = contact.Id,
                IsIncoming = false,
                Subject = subject.Length > 300 ? subject[..300] : subject,
                Message = replyMessage.Trim(),
                FromName = repliedByName,
                FromEmail = fromEmail,
                ToEmail = contact.Email,
                RepliedByUserId = repliedByUserId,
                EmailMessageId = messageId,
                MessageDate = DateTime.UtcNow
            });

            contact.IsRead = true;
            await _unitOfWork.Contacts.UpdateAsync(contact);
            await _unitOfWork.SaveChangesAsync();
            return new ReplyResult { ContactFound = true, Success = true, RecipientEmail = contact.Email };
        }

        await _auditLog.LogAsync(Domain.Entities.AuditActions.EmailFailed, nameof(Contact), contact.Id.ToString(),
            $"{repliedByName} tried to reply by email to {contact.Email} but sending failed — \"{subject}\"",
            new { To = contact.Email, Subject = subject, Message = replyMessage });

        return new ReplyResult
        {
            ContactFound = true,
            Success = false,
            ErrorMessage = "flash.contact.reply.failed"
        };
    }

    public async Task<Contact?> DeleteContactAsync(int id, string? deletedBy)
    {
        var contact = await _unitOfWork.Contacts.GetByIdAsync(id);
        if (contact == null)
        {
            return null;
        }

        contact.IsDeleted = true;
        contact.DeletedAt = DateTime.UtcNow;
        contact.DeletedBy = deletedBy;
        await _unitOfWork.Contacts.UpdateAsync(contact);
        await _unitOfWork.SaveChangesAsync();

        return contact;
    }

    public async Task<int> DeleteSelectedAsync(List<int> ids, string? deletedBy)
    {
        if (ids == null || ids.Count == 0)
            return 0;

        var contacts = await _unitOfWork.Contacts.Query()
            .Where(c => ids.Contains(c.Id))
            .ToListAsync();

        foreach (var contact in contacts)
        {
            contact.IsDeleted = true;
            contact.DeletedAt = DateTime.UtcNow;
            contact.DeletedBy = deletedBy;
            await _unitOfWork.Contacts.UpdateAsync(contact);
        }
        await _unitOfWork.SaveChangesAsync();

        return contacts.Count;
    }

    private string BuildReplyHtml(string encodedName, string replyMessage)
    {
        var b = EmailBrandView.From(_siteSettings);
        var body = string.Join("\n", new[]
        {
            EmailLayout.Paragraph(b.T($"Dear {encodedName},", $"প্রিয় {encodedName},")),
            EmailLayout.Paragraph(EmailLayout.Encode(replyMessage.Trim()).Replace("\n", "<br>")),
            EmailLayout.Paragraph(b.T($"Best regards,<br>{EmailLayout.Encode(b.Name)}", $"শুভেচ্ছান্তে,<br>{EmailLayout.Encode(b.Name)}"), muted: true)
        });
        return EmailLayout.Render(b, b.Name, body);
    }
}
