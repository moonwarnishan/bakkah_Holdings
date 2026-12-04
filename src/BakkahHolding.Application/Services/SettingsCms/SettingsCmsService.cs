using BakkahHolding.Application.Interfaces;
using BakkahHolding.Application.Settings;
using BakkahHolding.Domain.Entities;

namespace BakkahHolding.Application.Services.SettingsCms;

/// <summary>Outcome of saving one settings screen. <see cref="Errors"/> is keyed by setting key.</summary>
public sealed record SettingsSaveResult(bool Success, IReadOnlyDictionary<string, string> Errors, IReadOnlyList<string> ChangedKeys)
{
    public static SettingsSaveResult Ok(IReadOnlyList<string> changed) => new(true, new Dictionary<string, string>(), changed);
    public static SettingsSaveResult Fail(IReadOnlyDictionary<string, string> errors) => new(false, errors, Array.Empty<string>());
}

/// <summary>
/// Admin configuration screens (branding, theme, contact, social, footer, SEO, localization, email branding):
/// validates, saves through <see cref="ISiteSettings"/> (cache invalidated) and writes an audit log entry.
/// </summary>
public interface ISettingsCmsService
{
    Task<IReadOnlyDictionary<string, string>> GetAsync(string group, CancellationToken ct = default);

    /// <param name="group">One of <see cref="SettingsCmsValidator.EditableGroups"/>.</param>
    /// <param name="posted">Setting key to posted value. Keys of other groups are ignored.</param>
    Task<SettingsSaveResult> SaveAsync(string group, IReadOnlyDictionary<string, string?> posted, CancellationToken ct = default);

    /// <summary>Restores every theme token (light and dark) and the font family to the built-in Bakkah defaults.</summary>
    Task<SettingsSaveResult> ResetThemeAsync(CancellationToken ct = default);
}

public sealed class SettingsCmsService : ISettingsCmsService
{
    private const int AuditValueLimit = 200;

    private readonly ISiteSettings _settings;
    private readonly IAuditLogService _audit;
    private readonly ILocalizer _localizer;

    public SettingsCmsService(ISiteSettings settings, IAuditLogService audit, ILocalizer localizer)
    {
        _settings = settings;
        _audit = audit;
        _localizer = localizer;
    }

    public Task<IReadOnlyDictionary<string, string>> GetAsync(string group, CancellationToken ct = default)
    {
        if (!SettingsCmsValidator.EditableGroups.Contains(group))
            throw new ArgumentException("Unknown settings group.", nameof(group));
        return _settings.GetGroupAsync(group, ct);
    }

    public async Task<SettingsSaveResult> SaveAsync(string group, IReadOnlyDictionary<string, string?> posted, CancellationToken ct = default)
    {
        if (!SettingsCmsValidator.EditableGroups.Contains(group))
            return SettingsSaveResult.Fail(new Dictionary<string, string> { [group] = _localizer["settings.err.invalidChoice"] });

        // Only known, non-secret keys of this group may be written.
        var filtered = posted
            .Where(p => SettingsDefaults.GroupOf(p.Key) == group && !SettingsDefaults.IsSecretKey(p.Key))
            .ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);

        var normalized = SettingsCmsValidator.Validate(group, filtered, key => _localizer[key], out var errors);
        if (errors.Count > 0) return SettingsSaveResult.Fail(errors);

        return await PersistAsync(group, normalized, "settings", ct);
    }

    public async Task<SettingsSaveResult> ResetThemeAsync(CancellationToken ct = default)
    {
        var defaults = SettingsDefaults.All
            .Where(d => d.Group == SettingKeys.Groups.Theme)
            .ToDictionary(d => d.Key, d => d.Value, StringComparer.Ordinal);
        return await PersistAsync(SettingKeys.Groups.Theme, defaults, "theme reset", ct);
    }

    private async Task<SettingsSaveResult> PersistAsync(string group, Dictionary<string, string> values, string what, CancellationToken ct)
    {
        var current = await _settings.GetGroupAsync(group, ct);
        var changes = values
            .Where(v => !current.TryGetValue(v.Key, out var old) || !string.Equals(old, v.Value, StringComparison.Ordinal))
            .ToList();
        if (changes.Count == 0) return SettingsSaveResult.Ok(Array.Empty<string>());

        try
        {
            await _settings.SaveAsync(values.ToDictionary(v => v.Key, v => (string?)v.Value, StringComparer.Ordinal), ct);
        }
        catch (ArgumentException ex)
        {
            // ISiteSettings validates again; surface its message against the form as a whole.
            return SettingsSaveResult.Fail(new Dictionary<string, string> { [group] = ex.Message });
        }

        _settings.Invalidate();

        var details = changes.ToDictionary(
            c => c.Key,
            c => new
            {
                Old = Trim(current.TryGetValue(c.Key, out var o) ? o : null),
                New = Trim(c.Value)
            });
        await _audit.LogAsync(AuditActions.Updated, "SiteSettings", group,
            $"Site {what} '{group}' updated ({changes.Count} field(s) changed)", details);

        return SettingsSaveResult.Ok(changes.Select(c => c.Key).ToList());
    }

    private static string? Trim(string? value) =>
        value is { Length: > AuditValueLimit } ? value[..AuditValueLimit] + "..." : value;
}
