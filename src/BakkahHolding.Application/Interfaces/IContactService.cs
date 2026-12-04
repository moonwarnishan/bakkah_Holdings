using BakkahHolding.Domain.Entities;

namespace BakkahHolding.Application.Interfaces;

public interface IContactService
{
    Task<Contact> SubmitContactAsync(Contact contact);
    Task<IEnumerable<Contact>> GetAllContactsAsync();
    Task<Contact?> GetContactByIdAsync(int id);
    Task MarkAsReadAsync(int id);

    // Admin list/search
    Task<ContactsPageResult> GetContactsAsync(string? search, bool? isRead, int page, int pageSize);
    Task<Contact?> GetContactDetailsAsync(int id);
    Task MarkAsUnreadAsync(int id);
    Task<ReplyResult> ReplyAsync(int id, string replyMessage, string? repliedByUserId, string repliedByName);
    Task<Contact?> DeleteContactAsync(int id, string? deletedBy);
    Task<int> DeleteSelectedAsync(List<int> ids, string? deletedBy);
}

public class ContactsPageResult
{
    public List<Contact> Contacts { get; set; } = new();
    public int TotalItems { get; set; }
    public int TotalPages { get; set; }
    public int UnreadCount { get; set; }
}

public class ReplyResult
{
    public bool ContactFound { get; set; }
    public bool Success { get; set; }
    public string? ErrorMessage { get; set; }
    public string? RecipientEmail { get; set; }
}
