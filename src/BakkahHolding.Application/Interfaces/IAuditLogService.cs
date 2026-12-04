using BakkahHolding.Domain.Entities;

namespace BakkahHolding.Application.Interfaces;

/// <summary>
/// Read access to the audit trail plus a way to record events that are not database changes
/// (logins, emails sent, ...). Data changes are recorded automatically by the DbContext.
/// There is intentionally no update or delete operation.
/// </summary>
public interface IAuditLogService
{
    /// <summary>Records an event for the current request's user (or the explicit actor when given).</summary>
    Task LogAsync(string action, string entityType, string? entityId, string summary,
        object? details = null, AuditActor? actor = null);

    Task<AuditLogPage> SearchAsync(AuditLogQuery query);
    Task<AuditLog?> GetByIdAsync(long id);
    Task<AuditLogFilterOptions> GetFilterOptionsAsync();
}

/// <summary>Explicit actor, for events where the request has no signed-in user yet (e.g. a login).</summary>
public class AuditActor
{
    public string? UserId { get; set; }
    public string UserName { get; set; } = string.Empty;
    public string? Email { get; set; }
    public string? Roles { get; set; }
}

public class AuditLogQuery
{
    public string? Search { get; set; }
    public string? User { get; set; }
    public string? Role { get; set; }
    public string? Action { get; set; }
    public string? EntityType { get; set; }
    public string? EntityId { get; set; }
    public DateTime? FromUtc { get; set; }
    public DateTime? ToUtc { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 50;
}

public class AuditLogPage
{
    public List<AuditLog> Items { get; set; } = new();
    public int TotalItems { get; set; }
    public int TotalPages { get; set; }
}

public class AuditLogFilterOptions
{
    public List<string> Actions { get; set; } = new();
    public List<string> EntityTypes { get; set; } = new();
}
