using Microsoft.EntityFrameworkCore;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Application.Services.Leads;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Infrastructure.Data;

namespace BakkahHolding.Infrastructure.Services.Leads;

/// <summary>Append-only lead timeline + first-response / last-activity bookkeeping. FOUNDATION-OWNED.</summary>
public sealed class LeadActivityService : ILeadActivityService
{
    /// <summary>Types a person may log by hand from the UI.</summary>
    private static readonly HashSet<LeadActivityType> ManualTypes = new()
    {
        LeadActivityType.Call, LeadActivityType.Meeting, LeadActivityType.SiteVisit, LeadActivityType.WhatsAppManual, LeadActivityType.Note
    };

    /// <summary>Human contact that stops the first-response SLA clock.</summary>
    private static readonly HashSet<LeadActivityType> FirstResponseTypes = new()
    {
        LeadActivityType.Call, LeadActivityType.Email, LeadActivityType.WhatsAppManual, LeadActivityType.Meeting, LeadActivityType.SiteVisit
    };

    /// <summary>Bookkeeping rows that must not reset the "no activity" (stale) clock.</summary>
    private static readonly HashSet<LeadActivityType> PassiveTypes = new()
    {
        LeadActivityType.StaleAlert, LeadActivityType.SlaBreached, LeadActivityType.Escalated, LeadActivityType.ScoreChanged,
        LeadActivityType.Ai, LeadActivityType.TagChanged, LeadActivityType.Anonymized, LeadActivityType.ConsentRecorded
    };

    private readonly ApplicationDbContext _db;

    public LeadActivityService(ApplicationDbContext db) => _db = db;

    public async Task<LeadActivity> AddAsync(LeadActivityRequest request, bool saveChanges = true, CancellationToken ct = default)
    {
        var lead = await _db.Leads.FirstOrDefaultAsync(l => l.Id == request.LeadId, ct)
            ?? throw new InvalidOperationException("Lead not found.");

        var at = request.OccurredAtUtc ?? DateTime.UtcNow;
        var actorName = request.ActorName;
        if (actorName == null && request.ActorUserId != null && !request.IsSystem)
        {
            actorName = await _db.Users.AsNoTracking().Where(u => u.Id == request.ActorUserId)
                .Select(u => (u.FirstName + " " + u.LastName).Trim()).FirstOrDefaultAsync(ct);
            if (string.IsNullOrWhiteSpace(actorName)) actorName = null;
        }

        var activity = new LeadActivity
        {
            LeadId = request.LeadId,
            Type = request.Type,
            Direction = request.Direction,
            Title = Cut(request.Title, 300),
            Body = Cut(request.Body, 4000),
            DataJson = request.DataJson,
            FromStageId = request.FromStageId,
            ToStageId = request.ToStageId,
            DurationMinutes = request.DurationMinutes,
            MessageId = Cut(request.MessageId, 300),
            ActorUserId = request.ActorUserId,
            ActorName = Cut(actorName, 200),
            IsSystem = request.IsSystem,
            OccurredAt = at,
            CreatedAt = DateTime.UtcNow
        };
        _db.LeadActivities.Add(activity);

        if (!PassiveTypes.Contains(request.Type) && at > lead.LastActivityAt) lead.LastActivityAt = at;

        if (!request.IsSystem && lead.FirstResponseAt == null && FirstResponseTypes.Contains(request.Type)
            && request.Direction != LeadActivityDirection.Inbound)
        {
            lead.FirstResponseAt = at;
        }

        if (saveChanges) await _db.SaveChangesAsync(ct);
        return activity;
    }

    public async Task<LeadResult> LogAsync(LeadActivityRequest request, LeadScope scope, CancellationToken ct = default)
    {
        if (!ManualTypes.Contains(request.Type)) return LeadResult.Fail("leads.err.invalidActivityType");
        if (request.IsSystem) return LeadResult.Fail("leads.err.invalidActivityType");

        var visible = await LeadScopeFilter.Apply(_db.Leads.AsNoTracking(), scope).AnyAsync(l => l.Id == request.LeadId, ct);
        if (!visible) return LeadResult.Fail("leads.err.notFound");

        await AddAsync(request, true, ct);
        return LeadResult.Ok(request.LeadId);
    }

    public async Task<IReadOnlyList<LeadActivity>> ListAsync(int leadId, LeadScope scope, LeadActivityFilter? filter = null,
        int take = 50, long? beforeId = null, CancellationToken ct = default)
    {
        var visible = await LeadScopeFilter.Apply(_db.Leads.AsNoTracking(), scope).AnyAsync(l => l.Id == leadId, ct);
        if (!visible) return Array.Empty<LeadActivity>();

        var q = _db.LeadActivities.AsNoTracking().Where(a => a.LeadId == leadId);
        if (beforeId.HasValue) q = q.Where(a => a.Id < beforeId.Value);
        if (filter?.Types is { Count: > 0 } types) q = q.Where(a => types.Contains(a.Type));
        if (filter?.HideSystem == true) q = q.Where(a => !a.IsSystem);

        return await q.OrderByDescending(a => a.OccurredAt).ThenByDescending(a => a.Id)
            .Take(Math.Clamp(take, 1, 200)).ToListAsync(ct);
    }

    private static string? Cut(string? s, int max) => s == null ? null : (s.Length <= max ? s : s[..max]);
}
