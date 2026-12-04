namespace BakkahHolding.Application.Interfaces;

public interface IEmailService
{
    Task<bool> SendEmailAsync(string to, string subject, string body, bool isHtml = true);

    /// <summary>
    /// Sends an email with an explicit Message-ID (and optional In-Reply-To/References), so that
    /// the recipient's answer can be matched back to the conversation it belongs to.
    /// </summary>
    Task<bool> SendThreadedEmailAsync(string to, string subject, string htmlBody, string messageId, IReadOnlyList<string>? references = null);

    /// <summary>The address replies come back to (the configured From email), or null when SMTP is not set up.</summary>
    Task<string?> GetFromEmailAsync();
    Task<bool> SendPasswordResetEmailAsync(string to, string userName, string resetLink);
    Task<bool> SendWelcomeEmailAsync(string to, string userName);
    Task<bool> SendContactFormEmailAsync(string fromName, string fromEmail, string subject, string message);
    Task<bool> SendVerificationEmailAsync(string to, string userName, string verificationLink);
    Task<string?> TestSmtpConnectionAsync();
    Task<bool> IsSmtpConfiguredAsync();
}

public class SmtpSettings
{
    public string Host { get; set; } = string.Empty;
    public int Port { get; set; } = 587;
    public string Username { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    public string FromEmail { get; set; } = string.Empty;
    public string FromName { get; set; } = string.Empty;
    public bool EnableSsl { get; set; } = true;
    public bool IsConfigured => !string.IsNullOrEmpty(Host) && !string.IsNullOrEmpty(Username) && !string.IsNullOrEmpty(FromEmail);
}
