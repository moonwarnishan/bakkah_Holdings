using Microsoft.EntityFrameworkCore;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Application.Services.Leads;
using BakkahHolding.Infrastructure.Data;

namespace BakkahHolding.Infrastructure.Services.Leads.Capture;

/// <summary>Read helpers for the LM1 panels and for the redirects of the old inquiry screens. Scope aware.</summary>
public sealed class LeadCaptureQueries : ILeadMergeQueries, ILeadLegacyLookup
{
    private readonly ApplicationDbContext _db;

    public LeadCaptureQueries(ApplicationDbContext db) => _db = db;

    public async Task<IReadOnlyList<LeadMergedItem>> GetMergedIntoAsync(int primaryLeadId, LeadScope scope, CancellationToken ct = default)
    {
        if (!await LeadScopeFilter.Apply(_db.Leads.AsNoTracking(), scope).AnyAsync(l => l.Id == primaryLeadId, ct))
            return Array.Empty<LeadMergedItem>();

        // Only secondaries the viewer may see (a merged-away lead keeps its own owner).
        var rows = await LeadScopeFilter.Apply(_db.Leads.AsNoTracking(), scope)
            .Where(l => l.MergedIntoLeadId == primaryLeadId)
            .OrderByDescending(l => l.MergedAt)
            .Select(l => new { l.Id, l.ReferenceNo, l.Name, l.MergedAt, l.AnonymizedAt })
            .ToListAsync(ct);
        return rows.Select(r => new LeadMergedItem(r.Id, r.ReferenceNo, r.Name, r.MergedAt, r.AnonymizedAt != null)).ToList();
    }

    public async Task<LeadMergedIntoInfo?> GetMergedIntoPrimaryAsync(int leadId, LeadScope scope, CancellationToken ct = default)
    {
        var primaryId = await LeadScopeFilter.Apply(_db.Leads.AsNoTracking(), scope)
            .Where(l => l.Id == leadId && l.MergedIntoLeadId != null)
            .Select(l => l.MergedIntoLeadId).FirstOrDefaultAsync(ct);
        if (primaryId == null) return null;

        var visible = await LeadScopeFilter.Apply(_db.Leads.AsNoTracking(), scope)
            .Where(l => l.Id == primaryId.Value).Select(l => l.ReferenceNo).FirstOrDefaultAsync(ct);
        return visible == null
            ? new LeadMergedIntoInfo(primaryId.Value, string.Empty, false)
            : new LeadMergedIntoInfo(primaryId.Value, visible, true);
    }

    public Task<int?> FindLeadIdByConsultAsync(int consultId, CancellationToken ct = default) =>
        ResolveAsync(l => l.LegacyConsultId == consultId, LeadMarkers.Consult(consultId), ct);

    public Task<int?> FindLeadIdByContactAsync(int contactId, CancellationToken ct = default) =>
        ResolveAsync(l => l.LegacyContactId == contactId, LeadMarkers.Contact(contactId), ct);

    private async Task<int?> ResolveAsync(System.Linq.Expressions.Expression<Func<BakkahHolding.Domain.Entities.Lead, bool>> byColumn, string marker, CancellationToken ct)
    {
        int? id = await _db.Leads.AsNoTracking().Where(byColumn).Select(l => (int?)l.Id).FirstOrDefaultAsync(ct);
        if (id == null)
            id = await _db.LeadActivities.AsNoTracking().Where(a => a.MessageId == marker).Select(a => (int?)a.LeadId).FirstOrDefaultAsync(ct);
        if (id == null) return null;

        // A manually merged lead redirects to the lead it went into (bounded walk, no loops).
        for (var hop = 0; hop < 5; hop++)
        {
            var current = id.Value;
            var next = await _db.Leads.AsNoTracking().Where(l => l.Id == current).Select(l => l.MergedIntoLeadId).FirstOrDefaultAsync(ct);
            if (next == null) break;
            id = next;
        }
        // The lead must still exist (soft-deleted rows are filtered out).
        var cur = id.Value;
        return await _db.Leads.AsNoTracking().AnyAsync(l => l.Id == cur, ct) ? id : null;
    }
}
