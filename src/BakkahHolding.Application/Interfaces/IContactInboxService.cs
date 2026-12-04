namespace BakkahHolding.Application.Interfaces;

/// <summary>Imports visitors' email answers to our contact replies from the mailbox (IMAP).</summary>
public interface IContactInboxService
{
    /// <summary>Checks the mailbox once. Never throws; the result says what happened.</summary>
    Task<InboxSyncResult> SyncAsync(CancellationToken cancellationToken = default);
}

public class InboxSyncResult
{
    public bool Enabled { get; set; }
    public bool Success { get; set; }
    public int Imported { get; set; }
    public string? Error { get; set; }
}

public class ImapSettingsDto
{
    public bool Enabled { get; set; }
    public string? Host { get; set; }
    public int Port { get; set; } = 993;
    public bool UseSsl { get; set; } = true;
    /// <summary>Blank = use the SMTP username.</summary>
    public string? Username { get; set; }
    /// <summary>Blank = use the SMTP password.</summary>
    public string? Password { get; set; }
    /// <summary>True when an IMAP password is stored (the password itself is never sent to the browser).</summary>
    public bool HasPassword { get; set; }
    public string Folder { get; set; } = "INBOX";
    public int LookbackDays { get; set; } = 30;
}
