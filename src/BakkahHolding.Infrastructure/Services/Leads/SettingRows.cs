using System.Globalization;
using Microsoft.EntityFrameworkCore;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Infrastructure.Data;

namespace BakkahHolding.Infrastructure.Services.Leads;

/// <summary>Tiny helper over the Setting table for the lead and AI settings (own key prefixes, own group).</summary>
internal static class SettingRows
{
    public static async Task<Dictionary<string, string?>> LoadAsync(ApplicationDbContext db, string prefix, CancellationToken ct)
    {
        return await db.Settings.AsNoTracking()
            .Where(s => s.Key.StartsWith(prefix))
            .ToDictionaryAsync(s => s.Key, s => s.Value, StringComparer.Ordinal, ct);
    }

    /// <summary>Insert or update. Must be followed by SaveChanges. Existing rows keep their group.</summary>
    public static async Task UpsertAsync(ApplicationDbContext db, string group, IReadOnlyDictionary<string, string> values, CancellationToken ct)
    {
        if (values.Count == 0) return;
        var keys = values.Keys.ToList();
        var existing = await db.Settings.Where(s => keys.Contains(s.Key)).ToDictionaryAsync(s => s.Key, StringComparer.Ordinal, ct);
        foreach (var (key, value) in values)
        {
            if (existing.TryGetValue(key, out var row)) row.Value = value;
            else db.Settings.Add(new Setting { Key = key, Value = value, Group = group });
        }
    }

    public static async Task InsertMissingAsync(ApplicationDbContext db, string group, IReadOnlyDictionary<string, string> defaults, CancellationToken ct)
    {
        var keys = defaults.Keys.ToList();
        var have = (await db.Settings.AsNoTracking().Where(s => keys.Contains(s.Key)).Select(s => s.Key).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        foreach (var (key, value) in defaults.Where(d => !have.Contains(d.Key)))
            db.Settings.Add(new Setting { Key = key, Value = value, Group = group });
        if (db.ChangeTracker.HasChanges()) await db.SaveChangesAsync(ct);
    }

    public static string Str(IReadOnlyDictionary<string, string?> d, string key, string fallback) =>
        d.TryGetValue(key, out var v) && v != null ? v : fallback;

    public static int Int(IReadOnlyDictionary<string, string?> d, string key, int fallback) =>
        d.TryGetValue(key, out var v) && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) ? i : fallback;

    public static long Long(IReadOnlyDictionary<string, string?> d, string key, long fallback) =>
        d.TryGetValue(key, out var v) && long.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) ? i : fallback;

    public static decimal Dec(IReadOnlyDictionary<string, string?> d, string key, decimal fallback) =>
        d.TryGetValue(key, out var v) && decimal.TryParse(v, NumberStyles.Number, CultureInfo.InvariantCulture, out var i) ? i : fallback;

    public static double Dbl(IReadOnlyDictionary<string, string?> d, string key, double fallback) =>
        d.TryGetValue(key, out var v) && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var i) ? i : fallback;

    public static bool Bool(IReadOnlyDictionary<string, string?> d, string key, bool fallback) =>
        d.TryGetValue(key, out var v) && bool.TryParse(v, out var b) ? b : fallback;

    public static string B(bool v) => v ? "true" : "false";
    public static string I(int v) => v.ToString(CultureInfo.InvariantCulture);
    public static string L(long v) => v.ToString(CultureInfo.InvariantCulture);
    public static string D(decimal v) => v.ToString(CultureInfo.InvariantCulture);
    public static string F(double v) => v.ToString(CultureInfo.InvariantCulture);
}
