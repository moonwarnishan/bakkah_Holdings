using System.ComponentModel.DataAnnotations;

namespace BakkahHolding.Domain.Entities;

/// <summary>
/// One immutable record of something that happened in the application: who did what, to which
/// record, when, from where, and (for data changes) the old and new values.
/// Rows are insert-only: the application refuses to update or delete them and a database trigger
/// (see the AddAuditLog migration) rejects UPDATE/DELETE statements as well. Deliberately not a
/// BaseEntity, so there is no soft-delete flag to flip.
/// </summary>
public class AuditLog
{
    public long Id { get; set; }

    public DateTime Timestamp { get; set; } = DateTime.UtcNow;

    // Actor (null UserId = anonymous visitor or the system itself)
    [StringLength(450)]
    public string? UserId { get; set; }
    [StringLength(256)]
    public string UserName { get; set; } = string.Empty;
    [StringLength(256)]
    public string? UserEmail { get; set; }
    [StringLength(200)]
    public string? UserRoles { get; set; }

    // What happened
    [StringLength(50)]
    public string Action { get; set; } = string.Empty;
    [StringLength(100)]
    public string EntityType { get; set; } = string.Empty;
    [StringLength(100)]
    public string? EntityId { get; set; }
    [StringLength(2000)]
    public string Summary { get; set; } = string.Empty;

    /// <summary>JSON: { "Field": { "Old": ..., "New": ... } } for data changes, or free-form details.</summary>
    public string? Changes { get; set; }

    // Request context
    [StringLength(64)]
    public string? IpAddress { get; set; }
    [StringLength(512)]
    public string? UserAgent { get; set; }
    [StringLength(10)]
    public string? HttpMethod { get; set; }
    [StringLength(2048)]
    public string? RequestPath { get; set; }
}

public static class AuditActions
{
    public const string Created = "Created";
    public const string Updated = "Updated";
    public const string Deleted = "Deleted";
    public const string Restored = "Restored";
    public const string Login = "Login";
    public const string LoginFailed = "LoginFailed";
    public const string Logout = "Logout";
    public const string Impersonate = "Impersonate";
    public const string EmailSent = "EmailSent";
    public const string EmailFailed = "EmailFailed";
}
