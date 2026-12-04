using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Infrastructure.Data;

namespace BakkahHolding.Infrastructure.Services.Leads;

/// <summary>Typed lead settings over Setting rows (group "leads"). FOUNDATION-OWNED.</summary>
public sealed class LeadSettingsService : ILeadSettingsService
{
    private const string CacheKey = "leads.settings.model";
    private static readonly TimeSpan CacheFor = TimeSpan.FromSeconds(60);

    private readonly ApplicationDbContext _db;
    private readonly IMemoryCache _cache;

    public LeadSettingsService(ApplicationDbContext db, IMemoryCache cache)
    {
        _db = db;
        _cache = cache;
    }

    public async Task<LeadSettingsModel> GetAsync(CancellationToken ct = default)
    {
        if (_cache.TryGetValue(CacheKey, out LeadSettingsModel? cached) && cached != null) return Clone(cached);

        var d = await SettingRows.LoadAsync(_db, "leads.", ct);
        var def = new LeadSettingsModel();
        var m = new LeadSettingsModel
        {
            SlaMinutes = SettingRows.Int(d, LeadSettingKeys.SlaMinutes, def.SlaMinutes),
            SlaEscalationMinutes = SettingRows.Int(d, LeadSettingKeys.SlaEscalationMinutes, def.SlaEscalationMinutes),
            StaleDays = SettingRows.Int(d, LeadSettingKeys.StaleDays, def.StaleDays),
            ReopenWindowDays = SettingRows.Int(d, LeadSettingKeys.ReopenWindowDays, def.ReopenWindowDays),
            RoundRobinEnabled = SettingRows.Bool(d, LeadSettingKeys.RoundRobinEnabled, def.RoundRobinEnabled),
            AutoAssignOnCreate = SettingRows.Bool(d, LeadSettingKeys.AutoAssignOnCreate, def.AutoAssignOnCreate),
            NotifyManagersOnUnassigned = SettingRows.Bool(d, LeadSettingKeys.NotifyManagersOnUnassigned, def.NotifyManagersOnUnassigned),
            EmailNotificationsEnabled = SettingRows.Bool(d, LeadSettingKeys.EmailNotificationsEnabled, def.EmailNotificationsEnabled),
            EscalationUserId = Blank(SettingRows.Str(d, LeadSettingKeys.EscalationUserId, "")),
            WarmScoreThreshold = SettingRows.Int(d, LeadSettingKeys.WarmScoreThreshold, def.WarmScoreThreshold),
            HotScoreThreshold = SettingRows.Int(d, LeadSettingKeys.HotScoreThreshold, def.HotScoreThreshold),
            DuplicateScoreBump = SettingRows.Int(d, LeadSettingKeys.DuplicateScoreBump, def.DuplicateScoreBump),
            RequireConsent = SettingRows.Bool(d, LeadSettingKeys.RequireConsent, def.RequireConsent),
            ConsentTextEn = SettingRows.Str(d, LeadSettingKeys.ConsentTextEn, def.ConsentTextEn),
            ConsentTextBn = SettingRows.Str(d, LeadSettingKeys.ConsentTextBn, def.ConsentTextBn),
            ConsentVersion = SettingRows.Str(d, LeadSettingKeys.ConsentVersion, def.ConsentVersion),
            ImportMaxRows = SettingRows.Int(d, LeadSettingKeys.ImportMaxRows, def.ImportMaxRows),
            BoardCardsPerColumn = SettingRows.Int(d, LeadSettingKeys.BoardCardsPerColumn, def.BoardCardsPerColumn)
        };
        Normalize(m);
        _cache.Set(CacheKey, m, CacheFor);
        return Clone(m);
    }

    public async Task SaveAsync(LeadSettingsModel model, string actorUserId, CancellationToken ct = default)
    {
        var m = Clone(model);
        Normalize(m);
        var rows = Rows(m);
        await SettingRows.UpsertAsync(_db, LeadSettingKeys.Group, rows, ct);
        await _db.SaveChangesAsync(ct);
        Invalidate();
    }

    public void Invalidate() => _cache.Remove(CacheKey);

    public async Task EnsureDefaultsAsync(CancellationToken ct = default)
    {
        await SettingRows.InsertMissingAsync(_db, LeadSettingKeys.Group, Rows(new LeadSettingsModel()), ct);
        Invalidate();
    }

    private static Dictionary<string, string> Rows(LeadSettingsModel m) => new(StringComparer.Ordinal)
    {
        [LeadSettingKeys.SlaMinutes] = SettingRows.I(m.SlaMinutes),
        [LeadSettingKeys.SlaEscalationMinutes] = SettingRows.I(m.SlaEscalationMinutes),
        [LeadSettingKeys.StaleDays] = SettingRows.I(m.StaleDays),
        [LeadSettingKeys.ReopenWindowDays] = SettingRows.I(m.ReopenWindowDays),
        [LeadSettingKeys.RoundRobinEnabled] = SettingRows.B(m.RoundRobinEnabled),
        [LeadSettingKeys.AutoAssignOnCreate] = SettingRows.B(m.AutoAssignOnCreate),
        [LeadSettingKeys.NotifyManagersOnUnassigned] = SettingRows.B(m.NotifyManagersOnUnassigned),
        [LeadSettingKeys.EmailNotificationsEnabled] = SettingRows.B(m.EmailNotificationsEnabled),
        [LeadSettingKeys.EscalationUserId] = m.EscalationUserId ?? "",
        [LeadSettingKeys.WarmScoreThreshold] = SettingRows.I(m.WarmScoreThreshold),
        [LeadSettingKeys.HotScoreThreshold] = SettingRows.I(m.HotScoreThreshold),
        [LeadSettingKeys.DuplicateScoreBump] = SettingRows.I(m.DuplicateScoreBump),
        [LeadSettingKeys.RequireConsent] = SettingRows.B(m.RequireConsent),
        [LeadSettingKeys.ConsentTextEn] = m.ConsentTextEn,
        [LeadSettingKeys.ConsentTextBn] = m.ConsentTextBn,
        [LeadSettingKeys.ConsentVersion] = m.ConsentVersion,
        [LeadSettingKeys.ImportMaxRows] = SettingRows.I(m.ImportMaxRows),
        [LeadSettingKeys.BoardCardsPerColumn] = SettingRows.I(m.BoardCardsPerColumn)
    };

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static void Normalize(LeadSettingsModel m)
    {
        m.SlaMinutes = Math.Clamp(m.SlaMinutes, 0, 60 * 24 * 30);
        m.SlaEscalationMinutes = Math.Clamp(m.SlaEscalationMinutes, 0, 60 * 24 * 30);
        m.StaleDays = Math.Clamp(m.StaleDays, 0, 3650);
        m.ReopenWindowDays = Math.Clamp(m.ReopenWindowDays, 0, 3650);
        m.WarmScoreThreshold = Math.Clamp(m.WarmScoreThreshold, 0, 1000);
        m.HotScoreThreshold = Math.Clamp(m.HotScoreThreshold, m.WarmScoreThreshold, 1000);
        m.DuplicateScoreBump = Math.Clamp(m.DuplicateScoreBump, 0, 100);
        m.ImportMaxRows = Math.Clamp(m.ImportMaxRows, 1, 50000);
        m.BoardCardsPerColumn = Math.Clamp(m.BoardCardsPerColumn, 5, 200);
        m.EscalationUserId = Blank(m.EscalationUserId);
        m.ConsentTextEn = (m.ConsentTextEn ?? "").Trim();
        m.ConsentTextBn = (m.ConsentTextBn ?? "").Trim();
        if (m.ConsentTextEn.Length > 1000) m.ConsentTextEn = m.ConsentTextEn[..1000];
        if (m.ConsentTextBn.Length > 1000) m.ConsentTextBn = m.ConsentTextBn[..1000];
        m.ConsentVersion = string.IsNullOrWhiteSpace(m.ConsentVersion) ? "1" : m.ConsentVersion.Trim();
        if (m.ConsentVersion.Length > 20) m.ConsentVersion = m.ConsentVersion[..20];
    }

    private static LeadSettingsModel Clone(LeadSettingsModel m) => new()
    {
        SlaMinutes = m.SlaMinutes,
        SlaEscalationMinutes = m.SlaEscalationMinutes,
        StaleDays = m.StaleDays,
        ReopenWindowDays = m.ReopenWindowDays,
        RoundRobinEnabled = m.RoundRobinEnabled,
        AutoAssignOnCreate = m.AutoAssignOnCreate,
        NotifyManagersOnUnassigned = m.NotifyManagersOnUnassigned,
        EmailNotificationsEnabled = m.EmailNotificationsEnabled,
        EscalationUserId = m.EscalationUserId,
        WarmScoreThreshold = m.WarmScoreThreshold,
        HotScoreThreshold = m.HotScoreThreshold,
        DuplicateScoreBump = m.DuplicateScoreBump,
        RequireConsent = m.RequireConsent,
        ConsentTextEn = m.ConsentTextEn,
        ConsentTextBn = m.ConsentTextBn,
        ConsentVersion = m.ConsentVersion,
        ImportMaxRows = m.ImportMaxRows,
        BoardCardsPerColumn = m.BoardCardsPerColumn
    };
}
