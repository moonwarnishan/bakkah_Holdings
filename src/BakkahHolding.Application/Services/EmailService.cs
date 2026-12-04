using Microsoft.Extensions.Logging;
using MimeKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Application.Services.SettingsCms;

namespace BakkahHolding.Application.Services;

public class EmailService : IEmailService
{
    private readonly ILogger<EmailService> _logger;
    private readonly Func<Task<SmtpSettings>> _getSmtpSettings;
    private readonly ISiteSettings? _siteSettings;
    private readonly ISecretProtector? _protector;

    /// <param name="siteSettings">Source of the e-mail branding (name, colour, footer, site address). Optional only so older
    /// construction code still compiles; without it the built-in defaults are used.</param>
    public EmailService(ILogger<EmailService> logger, Func<Task<SmtpSettings>> getSmtpSettings, ISiteSettings? siteSettings = null, ISecretProtector? protector = null)
    {
        _protector = protector;
        _logger = logger;
        _getSmtpSettings = getSmtpSettings;
        _siteSettings = siteSettings;
    }

    public async Task<bool> SendEmailAsync(string to, string subject, string body, bool isHtml = true)
    {
        try
        {
            var settings = await LoadSettingsAsync();
            if (!settings.IsConfigured)
            {
                _logger.LogWarning("SMTP is not configured. Email not sent to {To}", to);
                return false;
            }

            await SendWithMailKit(settings, to, subject, body, isHtml);
            _logger.LogInformation("Email sent successfully to {To}", to);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to send email to {To}", to);
            return false;
        }
    }

    public async Task<bool> SendThreadedEmailAsync(string to, string subject, string htmlBody, string messageId, IReadOnlyList<string>? references = null)
    {
        try
        {
            var settings = await LoadSettingsAsync();
            if (!settings.IsConfigured)
            {
                _logger.LogWarning("SMTP is not configured. Email not sent to {To}", to);
                return false;
            }

            await SendWithMailKit(settings, to, subject, htmlBody, isHtml: true, message =>
            {
                message.MessageId = messageId;
                if (references is { Count: > 0 })
                {
                    message.InReplyTo = references[^1];
                    foreach (var reference in references) message.References.Add(reference);
                }
            });
            _logger.LogInformation("Email {MessageId} sent successfully to {To}", messageId, to);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to send email to {To}", to);
            return false;
        }
    }

    public async Task<string?> GetFromEmailAsync()
    {
        var settings = await LoadSettingsAsync();
        if (!settings.IsConfigured) _logger.LogWarning("SMTP is not configured: no sender address available, email features are skipped.");
        return settings.IsConfigured ? settings.FromEmail : null;
    }

    public async Task<bool> SendPasswordResetEmailAsync(string to, string userName, string resetLink)
    {
        var b = Brand();
        var subject = b.T($"Reset Your Password - {b.Name}", $"পাসওয়ার্ড রিসেট করুন - {b.Name}");
        var body = string.Join("\n", new[]
        {
            EmailLayout.Paragraph(b.T($"Hello {EmailLayout.Encode(userName)},", $"হ্যালো {EmailLayout.Encode(userName)},")),
            EmailLayout.Paragraph(b.T(
                "We received a request to reset your password. Click the button below to create a new password:",
                "আমরা আপনার পাসওয়ার্ড রিসেটের অনুরোধ পেয়েছি। নতুন পাসওয়ার্ড তৈরি করতে নিচের বাটনে ক্লিক করুন:")),
            EmailLayout.Paragraph(b.T("This link will expire in 24 hours for security reasons.", "নিরাপত্তার কারণে এই লিংকটি ২৪ ঘণ্টা পরে মেয়াদোত্তীর্ণ হবে।"), muted: true),
            EmailLayout.Paragraph(b.T("If you didn't request this password reset, please ignore this email.", "আপনি যদি এই অনুরোধ না করে থাকেন তবে এই ইমেইলটি উপেক্ষা করুন।"), muted: true)
        });
        var html = EmailLayout.Render(b, b.T("Password Reset Request", "পাসওয়ার্ড রিসেটের অনুরোধ"), body, resetLink, b.T("Reset Password", "পাসওয়ার্ড রিসেট করুন"));
        return await SendEmailAsync(to, subject, html);
    }

    public async Task<bool> SendWelcomeEmailAsync(string to, string userName)
    {
        var b = Brand();
        var subject = b.T($"Welcome to {b.Name}!", $"{b.Name}-এ স্বাগতম!");
        var items = new[]
        {
            b.T("Save your favorite properties", "পছন্দের প্রপার্টি সংরক্ষণ করুন"),
            b.T("Get personalized property recommendations", "আপনার জন্য প্রপার্টির সুপারিশ পান"),
            b.T("Contact agents directly", "সরাসরি এজেন্টের সাথে যোগাযোগ করুন"),
            b.T("List your own properties", "নিজের প্রপার্টি তালিকাভুক্ত করুন")
        };
        var list = "<ul style='color:#555555;'>" + string.Concat(items.Select(i => $"<li>{EmailLayout.Encode(i)}</li>")) + "</ul>";
        var body = string.Join("\n", new[]
        {
            EmailLayout.Paragraph(b.T(
                $"Thank you for joining {EmailLayout.Encode(b.Name)}, {EmailLayout.Encode(userName)}.",
                $"{EmailLayout.Encode(b.Name)}-এ যোগ দেওয়ার জন্য ধন্যবাদ, {EmailLayout.Encode(userName)}।")),
            EmailLayout.Paragraph(b.T("With your new account, you can:", "আপনার নতুন অ্যাকাউন্ট দিয়ে আপনি পারবেন:")),
            list
        });
        var html = EmailLayout.Render(b, b.T($"Welcome, {userName}!", $"স্বাগতম, {userName}!"), body,
            b.BaseUrl + "/Property", b.T("Browse Properties", "প্রপার্টি দেখুন"));
        return await SendEmailAsync(to, subject, html);
    }

    public async Task<bool> SendContactFormEmailAsync(string fromName, string fromEmail, string subject, string message)
    {
        var settings = await LoadSettingsAsync();
        if (!settings.IsConfigured)
        {
            _logger.LogWarning("SMTP is not configured. Contact form email not sent.");
            return false;
        }

        // The site's own staff read this e-mail, in the site's default language.
        var b = Brand();
        var emailSubject = $"Contact Form: {subject}";
        var body = string.Join("\n", new[]
        {
            $"<p><strong>{EmailLayout.Encode(b.T("From", "প্রেরক"))}:</strong> {EmailLayout.Encode(fromName)}</p>",
            $"<p><strong>{EmailLayout.Encode(b.T("Email", "ইমেইল"))}:</strong> {EmailLayout.Encode(fromEmail)}</p>",
            $"<p><strong>{EmailLayout.Encode(b.T("Subject", "বিষয়"))}:</strong> {EmailLayout.Encode(subject)}</p>",
            "<hr style='border:none; border-top:1px solid #e0e0e0; margin:20px 0;'>",
            $"<p><strong>{EmailLayout.Encode(b.T("Message", "বার্তা"))}:</strong></p>",
            $"<div style='background:#f5f5f5; padding:15px; border-radius:5px;'>{EmailLayout.Encode(message).Replace("\n", "<br>")}</div>"
        });
        var html = EmailLayout.Render(b, b.T("New Contact Form Submission", "নতুন যোগাযোগ ফর্ম জমা"), body);
        return await SendEmailAsync(settings.FromEmail, emailSubject, html);
    }

    public async Task<bool> SendVerificationEmailAsync(string to, string userName, string verificationLink)
    {
        var b = Brand();
        var subject = b.T($"Verify Your Email - {b.Name}", $"আপনার ইমেইল যাচাই করুন - {b.Name}");
        var body = string.Join("\n", new[]
        {
            EmailLayout.Paragraph(b.T($"Hello {EmailLayout.Encode(userName)},", $"হ্যালো {EmailLayout.Encode(userName)},")),
            EmailLayout.Paragraph(b.T(
                "Thank you for registering! Please verify your email address by clicking the button below:",
                "নিবন্ধনের জন্য ধন্যবাদ! নিচের বাটনে ক্লিক করে আপনার ইমেইল ঠিকানা যাচাই করুন:")),
            EmailLayout.Paragraph(b.T("This link will expire in 24 hours.", "এই লিংকটি ২৪ ঘণ্টা পরে মেয়াদোত্তীর্ণ হবে।"), muted: true),
            EmailLayout.Paragraph(b.T("If you did not create an account, please ignore this email.", "আপনি যদি অ্যাকাউন্ট তৈরি না করে থাকেন তবে এই ইমেইলটি উপেক্ষা করুন।"), muted: true)
        });
        var html = EmailLayout.Render(b, b.T("Verify Your Email Address", "আপনার ইমেইল ঠিকানা যাচাই করুন"), body,
            verificationLink, b.T("Verify Email Address", "ইমেইল ঠিকানা যাচাই করুন"));
        return await SendEmailAsync(to, subject, html);
    }

    public async Task<string?> TestSmtpConnectionAsync()
    {
        try
        {
            var settings = await LoadSettingsAsync();
            if (!settings.IsConfigured)
                return "SMTP is not fully configured. Please fill in Host, Username, and From Email.";

            await SendWithMailKit(settings, settings.FromEmail, $"SMTP Test - {Brand().Name}",
                "This is a test email to verify SMTP configuration. If you receive this, your email settings are working correctly.", false);

            _logger.LogInformation("SMTP test successful");
            return null;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "SMTP test failed");
            return ex.InnerException?.Message ?? ex.Message;
        }
    }

    public async Task<bool> IsSmtpConfiguredAsync()
    {
        var settings = await LoadSettingsAsync();
        if (!settings.IsConfigured)
            _logger.LogWarning("SMTP is not configured: emails (password reset, verification, contact replies, rent reminders) will NOT be sent. Configure it in Admin > Settings > Email.");
        return settings.IsConfigured;
    }

    /// <summary>Reads the stored settings and decrypts the password (legacy plain text is passed through).</summary>
    private async Task<SmtpSettings> LoadSettingsAsync()
    {
        var settings = await _getSmtpSettings();
        if (MailSecretCodec.IsEncrypted(settings.Password) && _protector == null)
            _logger.LogWarning("SMTP password is encrypted but no secret protector is available; authentication will fail.");
        settings.Password = MailSecretCodec.Reveal(_protector, settings.Password) ?? string.Empty;
        return settings;
    }

    private EmailBrandView Brand() => EmailBrandView.From(_siteSettings);

    private async Task SendWithMailKit(SmtpSettings settings, string to, string subject, string body, bool isHtml,
        Action<MimeMessage>? configure = null)
    {
        var message = new MimeMessage();
        message.From.Add(new MailboxAddress(string.IsNullOrWhiteSpace(settings.FromName) ? Brand().Name : settings.FromName, settings.FromEmail));
        message.To.Add(MailboxAddress.Parse(to));
        message.Subject = subject;
        message.Body = new TextPart(isHtml ? MimeKit.Text.TextFormat.Html : MimeKit.Text.TextFormat.Plain)
        {
            Text = body
        };
        configure?.Invoke(message);

        using var client = new MailKit.Net.Smtp.SmtpClient();

        // MailKit's default is 2 minutes per operation. A black-holed SMTP host would hold a request
        // thread (and its DbContext / SQL connection) for that long per email. 30 s is plenty.
        client.Timeout = 30_000;

        var socketOptions = settings.Port switch
        {
            465 => SecureSocketOptions.SslOnConnect,
            587 => SecureSocketOptions.StartTlsWhenAvailable,
            _ => settings.EnableSsl ? SecureSocketOptions.StartTlsWhenAvailable : SecureSocketOptions.None
        };

        await client.ConnectAsync(settings.Host, settings.Port, socketOptions);

        if (!string.IsNullOrEmpty(settings.Username) && !string.IsNullOrEmpty(settings.Password))
            await client.AuthenticateAsync(settings.Username, settings.Password);

        await client.SendAsync(message);
        await client.DisconnectAsync(true);
    }
}
