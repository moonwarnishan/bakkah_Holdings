using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Infrastructure.Auditing;
using BakkahHolding.Infrastructure.Data;

namespace BakkahHolding.Infrastructure.Services;

public sealed class AuditLogService : IAuditLogService
{
    private readonly ApplicationDbContext _db;
    private readonly DbContextOptions<ApplicationDbContext> _options;
    private readonly ICurrentUserService _currentUser;
    private readonly ILogger<AuditLogService> _logger;

    public AuditLogService(
        ApplicationDbContext db,
        DbContextOptions<ApplicationDbContext> options,
        ICurrentUserService currentUser,
        ILogger<AuditLogService> logger)
    {
        _db = db;
        _options = options;
        _currentUser = currentUser;
        _logger = logger;
    }

    public async Task LogAsync(string action, string entityType, string? entityId, string summary,
        object? details = null, AuditActor? actor = null)
    {
        try
        {
            // A separate context, so recording an event never flushes the request's own pending changes.
            await using var db = new ApplicationDbContext(_options);

            actor ??= await AuditActorResolver.ResolveAsync(db, _currentUser, CancellationToken.None);
            var row = AuditActorResolver.NewEntry(_currentUser, actor);
            row.Action = AuditActorResolver.Truncate(action, 50)!;
            row.EntityType = AuditActorResolver.Truncate(entityType, 100)!;
            row.EntityId = AuditActorResolver.Truncate(entityId, 100);
            row.Summary = AuditActorResolver.Truncate(summary, 2000)!;
            row.Changes = details == null ? null : JsonSerializer.Serialize(details);

            db.AuditLogs.Add(row);
            await db.SaveChangesAsync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Could not write audit log entry {Action} {EntityType} {EntityId}: {Summary}",
                action, entityType, entityId, summary);
        }
    }

    public async Task<AuditLogPage> SearchAsync(AuditLogQuery q)
    {
        var query = _db.AuditLogs.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(q.Search))
        {
            var s = q.Search.Trim();
            query = query.Where(a => a.Summary.Contains(s) || a.EntityId == s || a.UserName.Contains(s)
                                     || (a.UserEmail != null && a.UserEmail.Contains(s))
                                     || (a.Changes != null && a.Changes.Contains(s)));
        }
        if (!string.IsNullOrWhiteSpace(q.User))
        {
            var u = q.User.Trim();
            query = query.Where(a => a.UserName.Contains(u) || (a.UserEmail != null && a.UserEmail.Contains(u)) || a.UserId == u);
        }
        if (!string.IsNullOrWhiteSpace(q.Role)) query = query.Where(a => a.UserRoles != null && a.UserRoles.Contains(q.Role));
        if (!string.IsNullOrWhiteSpace(q.Action)) query = query.Where(a => a.Action == q.Action);
        if (!string.IsNullOrWhiteSpace(q.EntityType)) query = query.Where(a => a.EntityType == q.EntityType);
        if (!string.IsNullOrWhiteSpace(q.EntityId)) query = query.Where(a => a.EntityId == q.EntityId);
        if (q.FromUtc.HasValue) query = query.Where(a => a.Timestamp >= q.FromUtc.Value);
        if (q.ToUtc.HasValue) query = query.Where(a => a.Timestamp < q.ToUtc.Value);

        var pageSize = Math.Clamp(q.PageSize, 10, 200);
        var total = await query.CountAsync();
        var totalPages = Math.Max(1, (int)Math.Ceiling(total / (double)pageSize));
        var page = Math.Clamp(q.Page, 1, totalPages);

        var items = await query
            .OrderByDescending(a => a.Timestamp).ThenByDescending(a => a.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        return new AuditLogPage { Items = items, TotalItems = total, TotalPages = totalPages };
    }

    public Task<AuditLog?> GetByIdAsync(long id) =>
        _db.AuditLogs.AsNoTracking().FirstOrDefaultAsync(a => a.Id == id);

    public async Task<AuditLogFilterOptions> GetFilterOptionsAsync() => new()
    {
        Actions = await _db.AuditLogs.AsNoTracking().Select(a => a.Action).Distinct().OrderBy(a => a).ToListAsync(),
        EntityTypes = await _db.AuditLogs.AsNoTracking().Select(a => a.EntityType).Distinct().OrderBy(a => a).ToListAsync()
    };
}
