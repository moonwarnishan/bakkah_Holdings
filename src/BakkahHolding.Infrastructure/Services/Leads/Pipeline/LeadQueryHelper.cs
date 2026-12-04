using Microsoft.EntityFrameworkCore;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Application.Services.Leads;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Infrastructure.Data;

namespace BakkahHolding.Infrastructure.Services.Leads.Pipeline;

/// <summary>
/// LM2: filter + projection shared by the Kanban board. The scope is ALWAYS applied first (LeadScopeFilter), merged-away
/// leads are always excluded. The lead LIST uses ILeadService.SearchAsync (LM1) with the same LeadSearchQuery contract.
/// </summary>
internal static class LeadQueryHelper
{
    /// <summary>Bangladesh has no daylight saving: business day boundaries are UTC+6 (same zone as DisplayTime).</summary>
    private static readonly TimeSpan BusinessOffset = TimeSpan.FromHours(6);

    public static IQueryable<Lead> ApplyFilter(IQueryable<Lead> source, LeadSearchQuery f, LeadScope scope, int staleDays, DateTime nowUtc)
    {
        var q = LeadScopeFilter.Apply(source, scope);
        if (!f.IncludeMerged) q = q.Where(l => l.MergedIntoLeadId == null);

        if (!string.IsNullOrWhiteSpace(f.Q))
        {
            var text = f.Q.Trim();
            if (text.Length > 100) text = text[..100];
            var phoneKey = LeadNormalizer.NormalizePhone(text);
            var emailKey = LeadNormalizer.NormalizeEmail(text);
            var digits = new string(text.Where(char.IsDigit).ToArray());
            q = q.Where(l => l.Name.Contains(text) || l.ReferenceNo.Contains(text)
                || (l.Email != null && l.Email.Contains(text))
                || (l.Phone != null && l.Phone.Contains(text))
                || (phoneKey != null && l.NormalizedPhone == phoneKey)
                || (emailKey != null && l.NormalizedEmail == emailKey)
                || (digits.Length >= 4 && l.NormalizedPhone != null && l.NormalizedPhone.Contains(digits)));
        }

        if (f.StageIds is { Count: > 0 }) { var ids = f.StageIds.ToList(); q = q.Where(l => ids.Contains(l.StageId)); }
        if (f.StageType.HasValue) { var t = f.StageType.Value; q = q.Where(l => l.Stage!.Type == t); }
        if (f.SourceIds is { Count: > 0 }) { var ids = f.SourceIds.ToList(); q = q.Where(l => ids.Contains(l.SourceId)); }
        if (f.Mine == true) { var me = scope.UserId; q = q.Where(l => l.OwnerUserId == me); }
        else if (f.Unassigned == true) q = q.Where(l => l.OwnerUserId == null);
        else if (!string.IsNullOrEmpty(f.OwnerUserId)) { var owner = f.OwnerUserId; q = q.Where(l => l.OwnerUserId == owner); }
        if (f.TeamId.HasValue) { var team = f.TeamId.Value; q = q.Where(l => l.TeamId == team); }
        if (f.TagIds is { Count: > 0 }) { var ids = f.TagIds.ToList(); q = q.Where(l => l.TagMaps.Any(m => ids.Contains(m.TagId))); }
        if (f.Temperature.HasValue) { var t = f.Temperature.Value; q = q.Where(l => l.Temperature == t); }
        if (f.MinScore.HasValue) { var s = f.MinScore.Value; q = q.Where(l => l.Score >= s); }
        if (f.CreatedFromUtc.HasValue) { var d = f.CreatedFromUtc.Value; q = q.Where(l => l.CreatedAt >= d); }
        if (f.CreatedToUtc.HasValue) { var d = f.CreatedToUtc.Value; q = q.Where(l => l.CreatedAt < d); }
        if (f.InterestType.HasValue) { var i = f.InterestType.Value; q = q.Where(l => l.InterestType == i); }
        if (f.PropertyId.HasValue) { var p = f.PropertyId.Value; q = q.Where(l => l.PropertyId == p); }
        if (f.ProjectId.HasValue) { var p = f.ProjectId.Value; q = q.Where(l => l.ProjectId == p); }
        if (f.ServiceItemId.HasValue) { var p = f.ServiceItemId.Value; q = q.Where(l => l.ServiceItemId == p); }
        if (!string.IsNullOrWhiteSpace(f.Campaign)) { var c = f.Campaign.Trim(); q = q.Where(l => l.UtmCampaign == c); }

        if (f.FollowUpOverdue == true) q = q.Where(l => !l.IsClosed && l.NextFollowUpAt != null && l.NextFollowUpAt < nowUtc);
        if (f.FollowUpToday == true)
        {
            var dayStart = nowUtc.Add(BusinessOffset).Date - BusinessOffset;
            var dayEnd = dayStart.AddDays(1);
            q = q.Where(l => !l.IsClosed && l.NextFollowUpAt != null && l.NextFollowUpAt >= dayStart && l.NextFollowUpAt < dayEnd);
        }
        if (f.Stale == true && staleDays > 0)
        {
            var cutoff = nowUtc.AddDays(-staleDays);
            q = q.Where(l => !l.IsClosed && l.LastActivityAt < cutoff);
        }
        if (f.SlaBreached == true) q = q.Where(l => !l.IsClosed && l.SlaDueAt != null && l.FirstResponseAt == null && l.SlaDueAt < nowUtc);
        if (f.HasOpenTask == true) q = q.Where(l => l.NextFollowUpAt != null);
        return q;
    }

    /// <summary>Projects leads (already scoped and ordered) to list items: owner names and tags are resolved in two extra queries.</summary>
    public static async Task<List<LeadListItem>> ProjectAsync(ApplicationDbContext db, IQueryable<Lead> ordered, int skip, int take, CancellationToken ct)
    {
        var rows = await ordered.Skip(skip).Take(take).Select(l => new
        {
            l.Id, l.ReferenceNo, l.Name, l.Phone, l.Email,
            l.StageId, StageNameEn = l.Stage!.NameEn, StageNameBn = l.Stage.NameBn, StageType = l.Stage.Type, StageColor = l.Stage.ColorToken,
            l.SourceId, SourceNameEn = l.Source!.NameEn, SourceNameBn = l.Source.NameBn,
            l.OwnerUserId, l.Score, l.Temperature, l.InterestType, l.PropertyId, l.ProjectId, l.ServiceItemId,
            PropertyTitle = l.Property != null ? l.Property.Title : null,
            ProjectTitle = l.Project != null ? l.Project.Title : null,
            ServiceName = l.ServiceItem != null ? l.ServiceItem.NameEn : null,
            l.CreatedAt, l.LastActivityAt, l.NextFollowUpAt, l.SlaDueAt, l.FirstResponseAt, l.DuplicateCount, l.IsClosed
        }).AsNoTracking().ToListAsync(ct);
        if (rows.Count == 0) return new List<LeadListItem>();

        var ownerIds = rows.Where(r => r.OwnerUserId != null).Select(r => r.OwnerUserId!).Distinct().ToList();
        var owners = ownerIds.Count == 0
            ? new Dictionary<string, string>()
            : (await db.Users.AsNoTracking().Where(u => ownerIds.Contains(u.Id))
                .Select(u => new { u.Id, u.FirstName, u.LastName, u.Email }).ToListAsync(ct))
                .ToDictionary(u => u.Id, u => OwnerName(u.FirstName, u.LastName, u.Email));

        var leadIds = rows.Select(r => r.Id).ToList();
        var tagRows = await db.LeadTagMaps.AsNoTracking()
            .Where(m => leadIds.Contains(m.LeadId) && m.Tag!.IsActive)
            .Select(m => new { m.LeadId, TagId = m.Tag!.Id, m.Tag.NameEn, m.Tag.NameBn, m.Tag.ColorToken }).ToListAsync(ct);
        var tags = tagRows.GroupBy(t => t.LeadId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<LeadTagInfo>)g.Select(t => new LeadTagInfo(t.TagId, t.NameEn, t.NameBn, t.ColorToken)).ToList());

        return rows.Select(r => new LeadListItem(
            r.Id, r.ReferenceNo, r.Name, r.Phone, r.Email,
            r.StageId, r.StageNameEn, r.StageNameBn, r.StageType, r.StageColor,
            r.SourceId, r.SourceNameEn, r.SourceNameBn,
            r.OwnerUserId, r.OwnerUserId != null && owners.TryGetValue(r.OwnerUserId, out var n) ? n : null,
            r.Score, r.Temperature, r.InterestType, r.PropertyId, r.ProjectId, r.ServiceItemId,
            r.PropertyTitle ?? r.ProjectTitle ?? r.ServiceName,
            r.CreatedAt, r.LastActivityAt, r.NextFollowUpAt, r.SlaDueAt, r.FirstResponseAt,
            r.DuplicateCount, r.IsClosed,
            tags.TryGetValue(r.Id, out var tg) ? tg : Array.Empty<LeadTagInfo>())).ToList();
    }

    public static string OwnerName(string? first, string? last, string? email)
    {
        var name = ((first ?? "") + " " + (last ?? "")).Trim();
        return name.Length > 0 ? name : (email ?? "");
    }
}
