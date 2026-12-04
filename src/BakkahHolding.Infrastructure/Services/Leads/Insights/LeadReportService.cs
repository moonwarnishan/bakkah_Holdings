using Microsoft.EntityFrameworkCore;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Application.Services.Leads;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Infrastructure.Data;

namespace BakkahHolding.Infrastructure.Services.Leads.Insights;

/// <summary>
/// LM5 reports. EVERY query starts from <see cref="LeadScopeFilter.Apply"/> (an agent only ever sees reports about leads they may view)
/// and hides merged-away leads. Leads are projected to a small row and aggregated in memory, which keeps the maths identical on SQL Server
/// and EF InMemory. Definitions:
/// funnel "Reached" = leads that ever stood in that stage or beyond (current stage + StageChanged history; Lost leads count up to where they were lost);
/// conversion rate = Won / Total of the group; KPI win rate = Won / (Won + Lost); lead value = ExpectedValue, else the listed price of the
/// property (not for rentals), else the maximum budget; aging = days since the lead was created (open leads).
/// </summary>
public sealed class LeadReportService : ILeadReportService, ILeadReportLookupService
{
    private readonly ApplicationDbContext _db;

    public LeadReportService(ApplicationDbContext db) => _db = db;

    // ------------------------------------------------------------------ rows

    private sealed class Row
    {
        public int Id { get; set; }
        public int StageId { get; set; }
        public int SourceId { get; set; }
        public string? OwnerUserId { get; set; }
        public string? Campaign { get; set; }
        public int? PropertyId { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime? FirstResponseAt { get; set; }
        public DateTime? SlaDueAt { get; set; }
        public DateTime? NextFollowUpAt { get; set; }
        public bool IsClosed { get; set; }
        public int? LostReasonId { get; set; }
        public decimal? ExpectedValue { get; set; }
        public decimal? PropertyPrice { get; set; }
        public decimal? BudgetMax { get; set; }
        public LeadInterestType InterestType { get; set; }
        public LeadStageType StageType { get; set; }

        public decimal Value => ExpectedValue
            ?? (InterestType != LeadInterestType.RentProperty ? PropertyPrice : null)
            ?? BudgetMax ?? 0m;
    }

    private sealed record StageChange(int LeadId, int? FromStageId, int? ToStageId);

    private IQueryable<Lead> Query(LeadReportFilter f, LeadScope scope)
    {
        var q = LeadScopeFilter.Apply(_db.Leads.AsNoTracking(), scope).Where(l => l.MergedIntoLeadId == null);
        if (f.FromUtc.HasValue) { var fromUtc = f.FromUtc.Value; q = q.Where(l => l.CreatedAt >= fromUtc); }
        if (f.ToUtc.HasValue) { var toUtc = f.ToUtc.Value; q = q.Where(l => l.CreatedAt < toUtc); }
        if (f.SourceId.HasValue) { var s = f.SourceId.Value; q = q.Where(l => l.SourceId == s); }
        if (!string.IsNullOrEmpty(f.OwnerUserId)) { var o = f.OwnerUserId; q = q.Where(l => l.OwnerUserId == o); }
        if (f.PropertyId.HasValue) { var p = f.PropertyId.Value; q = q.Where(l => l.PropertyId == p); }
        if (f.ProjectId.HasValue) { var p = f.ProjectId.Value; q = q.Where(l => l.ProjectId == p); }
        if (!string.IsNullOrWhiteSpace(f.Campaign)) { var c = f.Campaign.Trim(); q = q.Where(l => l.UtmCampaign == c); }
        if (f.TeamId.HasValue) { var t = f.TeamId.Value; q = q.Where(l => l.TeamId == t); }
        return q;
    }

    private async Task<Dictionary<int, LeadStage>> StagesAsync(CancellationToken ct) =>
        await _db.LeadStages.AsNoTracking().IgnoreQueryFilters().ToDictionaryAsync(s => s.Id, ct);

    private async Task<List<Row>> RowsAsync(IQueryable<Lead> q, IReadOnlyDictionary<int, LeadStage> stages, CancellationToken ct)
    {
        var rows = await q.Select(l => new Row
        {
            Id = l.Id,
            StageId = l.StageId,
            SourceId = l.SourceId,
            OwnerUserId = l.OwnerUserId,
            Campaign = l.UtmCampaign,
            PropertyId = l.PropertyId,
            CreatedAt = l.CreatedAt,
            FirstResponseAt = l.FirstResponseAt,
            SlaDueAt = l.SlaDueAt,
            NextFollowUpAt = l.NextFollowUpAt,
            IsClosed = l.IsClosed,
            LostReasonId = l.LostReasonId,
            ExpectedValue = l.ExpectedValue,
            PropertyPrice = l.Property != null ? (decimal?)l.Property.Price : null,
            BudgetMax = l.BudgetMax,
            InterestType = l.InterestType
        }).ToListAsync(ct);
        foreach (var r in rows)
            r.StageType = stages.TryGetValue(r.StageId, out var st) ? st.Type : (r.IsClosed ? LeadStageType.Lost : LeadStageType.Open);
        return rows;
    }

    private static decimal Pct(double part, double whole) => whole <= 0 ? 0m : Math.Round((decimal)(part / whole * 100d), 1);

    // ------------------------------------------------------------------ summary

    public async Task<LeadKpiSummary> GetSummaryAsync(LeadReportFilter filter, LeadScope scope, CancellationToken ct = default)
    {
        var stages = await StagesAsync(ct);
        var rows = await RowsAsync(Query(filter, scope), stages, ct);
        var now = DateTime.UtcNow;

        var won = rows.Where(r => r.StageType == LeadStageType.Won).ToList();
        var lost = rows.Count(r => r.StageType == LeadStageType.Lost);
        var open = rows.Where(r => !r.IsClosed && r.StageType == LeadStageType.Open).ToList();
        var inPeriod = filter.FromUtc.HasValue || filter.ToUtc.HasValue
            ? rows.Count
            : rows.Count(r => r.CreatedAt >= now.AddDays(-30));
        var responses = ResponseMinutes(rows);

        return new LeadKpiSummary(
            Total: rows.Count,
            Open: open.Count,
            Won: won.Count,
            Lost: lost,
            NewInPeriod: inPeriod,
            Overdue: open.Count(r => r.NextFollowUpAt != null && r.NextFollowUpAt < now),
            Unassigned: open.Count(r => string.IsNullOrEmpty(r.OwnerUserId)),
            WinRate: Pct(won.Count, won.Count + lost),
            WonValue: won.Sum(r => r.Value),
            AverageFirstResponseMinutes: responses.Count == 0 ? 0 : Math.Round(responses.Average(), 1));
    }

    // ------------------------------------------------------------------ funnel

    private sealed record Reach(List<LeadStage> Track, Dictionary<int, int> MaxIndex);

    /// <summary>The ordered open + won stages and, per lead, the furthest of them it ever reached.</summary>
    private async Task<(Reach Reach, List<Row> Rows, Dictionary<int, LeadStage> Stages)> ReachAsync(LeadReportFilter filter, LeadScope scope, CancellationToken ct)
    {
        var stages = await StagesAsync(ct);
        var baseQuery = Query(filter, scope);
        var rows = await RowsAsync(baseQuery, stages, ct);
        var leadIds = baseQuery.Select(l => l.Id);
        var changes = await _db.LeadActivities.AsNoTracking()
            .Where(a => a.Type == LeadActivityType.StageChanged && leadIds.Contains(a.LeadId))
            .Select(a => new StageChange(a.LeadId, a.FromStageId, a.ToStageId)).ToListAsync(ct);

        var used = new HashSet<int>(rows.Select(r => r.StageId));
        foreach (var c in changes)
        {
            if (c.FromStageId.HasValue) used.Add(c.FromStageId.Value);
            if (c.ToStageId.HasValue) used.Add(c.ToStageId.Value);
        }

        var track = stages.Values.Where(s => s.Type != LeadStageType.Lost && (s.IsActive || used.Contains(s.Id)))
            .OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToList();
        var index = track.Select((s, i) => (s.Id, i)).ToDictionary(x => x.Id, x => x.i);

        var byLead = changes.GroupBy(c => c.LeadId).ToDictionary(g => g.Key, g => g.ToList());
        var max = new Dictionary<int, int>(rows.Count);
        foreach (var r in rows)
        {
            var best = -1;
            if (index.TryGetValue(r.StageId, out var cur)) best = cur;
            if (byLead.TryGetValue(r.Id, out var list))
                foreach (var c in list)
                {
                    if (c.FromStageId.HasValue && index.TryGetValue(c.FromStageId.Value, out var f)) best = Math.Max(best, f);
                    if (c.ToStageId.HasValue && index.TryGetValue(c.ToStageId.Value, out var t)) best = Math.Max(best, t);
                }
            // A lead lost without any recorded earlier stage was created in the first stage.
            max[r.Id] = track.Count == 0 ? -1 : Math.Max(best, 0);
        }
        return (new Reach(track, max), rows, stages);
    }

    public async Task<IReadOnlyList<LeadFunnelRow>> GetFunnelAsync(LeadReportFilter filter, LeadScope scope, CancellationToken ct = default)
    {
        var (reach, rows, stages) = await ReachAsync(filter, scope, ct);
        var result = new List<LeadFunnelRow>();
        var reachedBefore = 0;

        for (var i = 0; i < reach.Track.Count; i++)
        {
            var s = reach.Track[i];
            var reached = reach.MaxIndex.Values.Count(m => m >= i);
            var count = rows.Count(r => r.StageId == s.Id);
            var conversion = i == 0 ? (reached == 0 ? 0m : 100m) : Pct(reached, reachedBefore);
            result.Add(new LeadFunnelRow(s.Id, s.NameEn, s.NameBn, s.Type, s.ColorToken, count, reached, conversion));
            reachedBefore = reached;
        }

        var lostStages = stages.Values.Where(ls => ls.Type == LeadStageType.Lost && (ls.IsActive || rows.Any(r => r.StageId == ls.Id)))
            .OrderBy(ls => ls.SortOrder).ThenBy(ls => ls.Id).ToList();
        foreach (var lostStage in lostStages)
        {
            var count = rows.Count(r => r.StageId == lostStage.Id);
            result.Add(new LeadFunnelRow(lostStage.Id, lostStage.NameEn, lostStage.NameBn, lostStage.Type, lostStage.ColorToken, count, count, Pct(count, rows.Count)));
        }
        return result;
    }

    // ------------------------------------------------------------------ conversion

    public async Task<IReadOnlyList<LeadConversionRow>> GetConversionAsync(LeadReportDimension dimension, LeadReportFilter filter,
        LeadScope scope, CancellationToken ct = default)
    {
        if (dimension == LeadReportDimension.Stage)
        {
            var (reach, rows, _) = await ReachAsync(filter, scope, ct);
            var byId = rows.ToDictionary(r => r.Id);
            var list = new List<LeadConversionRow>();
            for (var i = 0; i < reach.Track.Count; i++)
            {
                var s = reach.Track[i];
                var ids = reach.MaxIndex.Where(kv => kv.Value >= i).Select(kv => kv.Key).ToList();
                var group = ids.Select(id => byId[id]).ToList();
                list.Add(Build(s.Id.ToString(), s.NameEn, s.NameBn, group));
            }
            return list;
        }

        var stages = await StagesAsync(ct);
        var all = await RowsAsync(Query(filter, scope), stages, ct);

        switch (dimension)
        {
            case LeadReportDimension.Source:
            {
                var names = await _db.LeadSources.AsNoTracking().IgnoreQueryFilters().ToDictionaryAsync(s => s.Id, ct);
                return Order(all.GroupBy(r => r.SourceId).Select(g =>
                {
                    names.TryGetValue(g.Key, out var s);
                    return Build(g.Key.ToString(), s?.NameEn ?? "-", s?.NameBn, g.ToList());
                }));
            }
            case LeadReportDimension.Campaign:
                return Order(all.GroupBy(r => (r.Campaign ?? string.Empty).Trim()).Select(g =>
                    Build(g.Key, g.Key.Length == 0 ? "-" : g.Key, null, g.ToList())));
            case LeadReportDimension.Agent:
            {
                var owners = all.Select(r => r.OwnerUserId).Where(o => !string.IsNullOrEmpty(o)).Distinct().Cast<string>().ToList();
                var names = await UserNamesAsync(owners, ct);
                return Order(all.GroupBy(r => r.OwnerUserId ?? string.Empty).Select(g =>
                    Build(g.Key, g.Key.Length == 0 ? "-" : names.GetValueOrDefault(g.Key, "-"), null, g.ToList())));
            }
            case LeadReportDimension.Property:
            {
                var withProperty = all.Where(r => r.PropertyId != null).ToList();
                var ids = withProperty.Select(r => r.PropertyId!.Value).Distinct().ToList();
                var props = await _db.Properties.AsNoTracking().IgnoreQueryFilters().Where(p => ids.Contains(p.Id))
                    .Select(p => new { p.Id, p.Title, p.TitleBn }).ToDictionaryAsync(p => p.Id, ct);
                return Order(withProperty.GroupBy(r => r.PropertyId!.Value).Select(g =>
                {
                    props.TryGetValue(g.Key, out var p);
                    return Build(g.Key.ToString(), p?.Title ?? "-", p?.TitleBn, g.ToList());
                })).Take(50).ToList();
            }
            default:
                return Array.Empty<LeadConversionRow>();
        }
    }

    private static IReadOnlyList<LeadConversionRow> Order(IEnumerable<LeadConversionRow> rows) =>
        rows.OrderByDescending(r => r.Total).ThenByDescending(r => r.Won).ThenBy(r => r.LabelEn, StringComparer.OrdinalIgnoreCase).ToList();

    private static LeadConversionRow Build(string key, string labelEn, string? labelBn, List<Row> group)
    {
        var won = group.Count(r => r.StageType == LeadStageType.Won);
        var lost = group.Count(r => r.StageType == LeadStageType.Lost);
        var open = group.Count - won - lost;
        return new LeadConversionRow(key, labelEn, labelBn, group.Count, won, lost, open, Pct(won, group.Count),
            group.Where(r => r.StageType == LeadStageType.Won).Sum(r => r.Value));
    }

    private async Task<Dictionary<string, string>> UserNamesAsync(IReadOnlyCollection<string> ids, CancellationToken ct)
    {
        if (ids.Count == 0) return new Dictionary<string, string>();
        var users = await _db.Users.AsNoTracking().Where(u => ids.Contains(u.Id))
            .Select(u => new { u.Id, u.FirstName, u.LastName, u.Email }).ToListAsync(ct);
        return users.ToDictionary(u => u.Id, u =>
        {
            var name = (u.FirstName + " " + u.LastName).Trim();
            return name.Length > 0 ? name : (u.Email ?? "-");
        });
    }

    // ------------------------------------------------------------------ response time / SLA

    private static List<double> ResponseMinutes(IEnumerable<Row> rows) =>
        rows.Where(r => r.FirstResponseAt != null)
            .Select(r => Math.Max(0d, (r.FirstResponseAt!.Value - r.CreatedAt).TotalMinutes)).ToList();

    private static double Median(List<double> values)
    {
        if (values.Count == 0) return 0;
        var sorted = values.OrderBy(v => v).ToList();
        var mid = sorted.Count / 2;
        return sorted.Count % 2 == 1 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) / 2d;
    }

    private static (int Within, int Breached, int Off) Sla(IEnumerable<Row> rows, DateTime now)
    {
        int within = 0, breached = 0, off = 0;
        foreach (var r in rows)
        {
            if (r.SlaDueAt == null) { off++; continue; }
            if (r.FirstResponseAt != null) { if (r.FirstResponseAt <= r.SlaDueAt) within++; else breached++; }
            else if (r.SlaDueAt < now) breached++;
        }
        return (within, breached, off);
    }

    /// <summary>ByAgent rows reuse <see cref="LeadConversionRow"/>: Total = leads with a first response, Won = within SLA, Lost = breached SLA,
    /// Open = SLA off, WinRate = average minutes, WonValue = median minutes.</summary>
    public async Task<LeadResponseTimeSummary> GetResponseTimeAsync(LeadReportFilter filter, LeadScope scope, CancellationToken ct = default)
    {
        var stages = await StagesAsync(ct);
        var rows = await RowsAsync(Query(filter, scope), stages, ct);
        var now = DateTime.UtcNow;

        var minutes = ResponseMinutes(rows);
        var (within, breached, off) = Sla(rows, now);

        var owners = rows.Select(r => r.OwnerUserId).Where(o => !string.IsNullOrEmpty(o)).Distinct().Cast<string>().ToList();
        var names = await UserNamesAsync(owners, ct);
        var byAgent = rows.GroupBy(r => r.OwnerUserId ?? string.Empty).Select(g =>
        {
            var m = ResponseMinutes(g);
            var s = Sla(g, now);
            return new LeadConversionRow(g.Key, g.Key.Length == 0 ? "-" : names.GetValueOrDefault(g.Key, "-"), null,
                m.Count, s.Within, s.Breached, s.Off,
                m.Count == 0 ? 0m : Math.Round((decimal)m.Average(), 1), (decimal)Math.Round(Median(m), 1));
        }).OrderByDescending(r => r.Total).ThenBy(r => r.LabelEn, StringComparer.OrdinalIgnoreCase).ToList();

        return new LeadResponseTimeSummary(minutes.Count, minutes.Count == 0 ? 0 : Math.Round(minutes.Average(), 1),
            Math.Round(Median(minutes), 1), within, breached, off, byAgent);
    }

    // ------------------------------------------------------------------ lost reasons

    public async Task<IReadOnlyList<LeadLostReasonRow>> GetLostReasonsAsync(LeadReportFilter filter, LeadScope scope, CancellationToken ct = default)
    {
        var stages = await StagesAsync(ct);
        var rows = (await RowsAsync(Query(filter, scope), stages, ct)).Where(r => r.StageType == LeadStageType.Lost).ToList();
        var reasons = await _db.LeadLostReasons.AsNoTracking().IgnoreQueryFilters().ToDictionaryAsync(r => r.Id, ct);

        return rows.GroupBy(r => r.LostReasonId).Select(g =>
        {
            LeadLostReason? reason = null;
            if (g.Key.HasValue) reasons.TryGetValue(g.Key.Value, out reason);
            return new LeadLostReasonRow(g.Key, reason?.NameEn ?? "-", reason?.NameBn, g.Count(), Pct(g.Count(), rows.Count));
        }).OrderByDescending(r => r.Count).ThenBy(r => r.NameEn, StringComparer.OrdinalIgnoreCase).ToList();
    }

    // ------------------------------------------------------------------ aging

    private static readonly (string Key, int From, int? To)[] AgeBuckets =
    {
        ("leads.insights.aging.d0_7", 0, 7), ("leads.insights.aging.d8_14", 8, 14), ("leads.insights.aging.d15_30", 15, 30),
        ("leads.insights.aging.d31_60", 31, 60), ("leads.insights.aging.d61_90", 61, 90), ("leads.insights.aging.d91_plus", 91, null)
    };

    public async Task<IReadOnlyList<LeadAgingBucket>> GetAgingAsync(LeadReportFilter filter, LeadScope scope, CancellationToken ct = default)
    {
        if (scope.Level == LeadScopeLevel.None) return Array.Empty<LeadAgingBucket>(); // no access: nothing, not even empty buckets
        var stages = await StagesAsync(ct);
        var open = (await RowsAsync(Query(filter, scope), stages, ct)).Where(r => !r.IsClosed && r.StageType == LeadStageType.Open).ToList();
        var now = DateTime.UtcNow;
        var ages = open.Select(r => Math.Max(0, (int)Math.Floor((now - r.CreatedAt).TotalDays))).ToList();
        return AgeBuckets.Select(b => new LeadAgingBucket(b.Key, b.From, b.To,
            ages.Count(a => a >= b.From && (b.To == null || a <= b.To)))).ToList();
    }

    // ------------------------------------------------------------------ forecast

    public async Task<IReadOnlyList<LeadForecastRow>> GetForecastAsync(LeadReportFilter filter, LeadScope scope, CancellationToken ct = default)
    {
        var stages = await StagesAsync(ct);
        var open = (await RowsAsync(Query(filter, scope), stages, ct)).Where(r => !r.IsClosed && r.StageType == LeadStageType.Open).ToList();
        var byStage = open.GroupBy(r => r.StageId).ToDictionary(g => g.Key, g => g.ToList());

        return stages.Values
            .Where(s => s.Type == LeadStageType.Open && (s.IsActive || byStage.ContainsKey(s.Id)))
            .OrderBy(s => s.SortOrder).ThenBy(s => s.Id)
            .Select(s =>
            {
                var group = byStage.GetValueOrDefault(s.Id) ?? new List<Row>();
                var value = group.Sum(r => r.Value);
                var prob = Math.Clamp(s.WinProbability, 0, 100);
                return new LeadForecastRow(s.Id, s.NameEn, s.NameBn, group.Count, value, prob, Math.Round(value * prob / 100m, 2));
            }).ToList();
    }

    // ------------------------------------------------------------------ filter options

    public async Task<LeadReportFilterOptions> GetFilterOptionsAsync(LeadScope scope, CancellationToken ct = default)
    {
        var scoped = LeadScopeFilter.Apply(_db.Leads.AsNoTracking(), scope).Where(l => l.MergedIntoLeadId == null);

        var sources = await _db.LeadSources.AsNoTracking().Where(s => s.IsActive).OrderBy(s => s.SortOrder).ThenBy(s => s.NameEn)
            .Select(s => new LeadFilterOption(s.Id.ToString(), s.NameEn, s.NameBn)).ToListAsync(ct);

        var ownerIds = await scoped.Where(l => l.OwnerUserId != null).Select(l => l.OwnerUserId!).Distinct().Take(300).ToListAsync(ct);
        var ownerNames = await UserNamesAsync(ownerIds, ct);
        var owners = ownerNames.OrderBy(o => o.Value, StringComparer.OrdinalIgnoreCase)
            .Select(o => new LeadFilterOption(o.Key, o.Value, null)).ToList();

        var propertyIds = await scoped.Where(l => l.PropertyId != null).Select(l => l.PropertyId!.Value).Distinct().Take(300).ToListAsync(ct);
        var properties = await _db.Properties.AsNoTracking().IgnoreQueryFilters().Where(p => propertyIds.Contains(p.Id))
            .OrderBy(p => p.Title).Select(p => new LeadFilterOption(p.Id.ToString(), p.Title, p.TitleBn)).ToListAsync(ct);

        var projectIds = await scoped.Where(l => l.ProjectId != null).Select(l => l.ProjectId!.Value).Distinct().Take(300).ToListAsync(ct);
        var projects = await _db.Projects.AsNoTracking().IgnoreQueryFilters().Where(p => projectIds.Contains(p.Id))
            .OrderBy(p => p.Title).Select(p => new LeadFilterOption(p.Id.ToString(), p.Title, p.TitleBn)).ToListAsync(ct);

        var campaigns = (await scoped.Where(l => l.UtmCampaign != null && l.UtmCampaign != "").Select(l => l.UtmCampaign!)
                .Distinct().Take(100).ToListAsync(ct))
            .OrderBy(c => c, StringComparer.OrdinalIgnoreCase).Select(c => new LeadFilterOption(c, c, null)).ToList();

        var teams = await _db.LeadTeams.AsNoTracking().Where(t => t.IsActive).OrderBy(t => t.NameEn)
            .Select(t => new LeadFilterOption(t.Id.ToString(), t.NameEn, t.NameBn)).ToListAsync(ct);

        return new LeadReportFilterOptions(sources, owners, properties, projects, campaigns, teams);
    }
}
