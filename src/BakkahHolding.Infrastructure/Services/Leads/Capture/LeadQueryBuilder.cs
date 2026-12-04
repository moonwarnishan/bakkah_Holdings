using BakkahHolding.Application.Interfaces;
using BakkahHolding.Application.Services.Leads;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Infrastructure.Data;

namespace BakkahHolding.Infrastructure.Services.Leads.Capture;

/// <summary>
/// Turns a <see cref="LeadSearchQuery"/> into a filtered IQueryable. The visibility scope is applied FIRST (LeadScopeFilter), so every
/// caller (list, export, ids for bulk actions) is scoped the same way. Does not page or sort.
/// </summary>
internal static class LeadQueryBuilder
{
    private static readonly TimeSpan Dhaka = TimeSpan.FromHours(6);

    public static IQueryable<Lead> Filter(ApplicationDbContext db, IQueryable<Lead> source, LeadSearchQuery query, LeadScope scope, LeadSettingsModel settings, DateTime nowUtc)
    {
        var q = LeadScopeFilter.Apply(source, scope);
        if (!query.IncludeMerged) q = q.Where(l => l.MergedIntoLeadId == null);

        if (!string.IsNullOrWhiteSpace(query.Q))
        {
            var text = query.Q.Trim();
            if (text.Length > 100) text = text[..100];
            var digits = new string(text.Where(c => c >= '0' && c <= '9').ToArray());
            var useDigits = digits.Length >= 4;
            q = q.Where(l => l.Name.Contains(text) || l.ReferenceNo.Contains(text)
                || (l.Email != null && l.Email.Contains(text))
                || (l.Phone != null && l.Phone.Contains(text))
                || (useDigits && l.NormalizedPhone != null && l.NormalizedPhone.Contains(digits)));
        }

        if (query.StageIds is { Count: > 0 } stageIds) q = q.Where(l => stageIds.Contains(l.StageId));
        if (query.StageType.HasValue)
        {
            var st = query.StageType.Value;
            q = q.Where(l => l.Stage!.Type == st);
        }
        if (query.SourceIds is { Count: > 0 } sourceIds) q = q.Where(l => sourceIds.Contains(l.SourceId));
        if (!string.IsNullOrEmpty(query.OwnerUserId))
        {
            var owner = query.OwnerUserId;
            q = q.Where(l => l.OwnerUserId == owner);
        }
        if (query.Unassigned == true) q = q.Where(l => l.OwnerUserId == null);
        if (query.Mine == true)
        {
            var me = scope.UserId;
            q = q.Where(l => l.OwnerUserId == me);
        }
        if (query.TeamId.HasValue)
        {
            var team = query.TeamId.Value;
            q = q.Where(l => l.TeamId == team);
        }
        if (query.TagIds is { Count: > 0 } tagIds) q = q.Where(l => l.TagMaps.Any(m => tagIds.Contains(m.TagId)));
        if (query.Temperature.HasValue)
        {
            var t = query.Temperature.Value;
            q = q.Where(l => l.Temperature == t);
        }
        if (query.MinScore.HasValue)
        {
            var s = query.MinScore.Value;
            q = q.Where(l => l.Score >= s);
        }
        if (query.CreatedFromUtc.HasValue)
        {
            var from = query.CreatedFromUtc.Value;
            q = q.Where(l => l.CreatedAt >= from);
        }
        if (query.CreatedToUtc.HasValue)
        {
            var to = query.CreatedToUtc.Value;
            q = q.Where(l => l.CreatedAt <= to);
        }
        if (query.FollowUpOverdue == true) q = q.Where(l => !l.IsClosed && l.NextFollowUpAt != null && l.NextFollowUpAt < nowUtc);
        if (query.FollowUpToday == true)
        {
            var start = (nowUtc + Dhaka).Date - Dhaka;
            var end = start.AddDays(1);
            q = q.Where(l => !l.IsClosed && l.NextFollowUpAt != null && l.NextFollowUpAt >= start && l.NextFollowUpAt < end);
        }
        if (query.Stale == true)
        {
            if (settings.StaleDays > 0)
            {
                var cutoff = nowUtc.AddDays(-settings.StaleDays);
                q = q.Where(l => !l.IsClosed && l.LastActivityAt < cutoff);
            }
            else q = q.Where(l => false);
        }
        if (query.SlaBreached == true)
            q = q.Where(l => !l.IsClosed && l.FirstResponseAt == null && l.SlaDueAt != null && l.SlaDueAt < nowUtc);
        if (query.HasOpenTask == true)
            q = q.Where(l => db.LeadTasks.Any(t => t.LeadId == l.Id && t.Status == LeadTaskStatus.Open));
        if (query.InterestType.HasValue)
        {
            var it = query.InterestType.Value;
            q = q.Where(l => l.InterestType == it);
        }
        if (query.PropertyId.HasValue)
        {
            var id = query.PropertyId.Value;
            q = q.Where(l => l.PropertyId == id);
        }
        if (query.ProjectId.HasValue)
        {
            var id = query.ProjectId.Value;
            q = q.Where(l => l.ProjectId == id);
        }
        if (query.ServiceItemId.HasValue)
        {
            var id = query.ServiceItemId.Value;
            q = q.Where(l => l.ServiceItemId == id);
        }
        if (!string.IsNullOrWhiteSpace(query.Campaign))
        {
            var c = query.Campaign.Trim();
            q = q.Where(l => l.UtmCampaign == c);
        }
        return q;
    }
}
