using BakkahHolding.Application.Settings;

namespace BakkahHolding.Application.Interfaces;

/// <summary>
/// The only way views and services read site configuration (branding, contact, currency, theme, payment
/// rules). Cached in memory; the cache is invalidated on every save. Never read Setting rows directly.
/// </summary>
public interface ISiteSettings
{
    /// <summary>
    /// Synchronous snapshot for views. Warmed per request by SiteContextMiddleware; if the database is not
    /// reachable yet (start-up) the built-in defaults are returned and not cached for long.
    /// </summary>
    SiteSettingsModel Current { get; }

    Task<SiteSettingsModel> GetAsync(CancellationToken ct = default);

    /// <summary>Drop the cache so the next read reloads from the database.</summary>
    void Invalidate();

    /// <summary>
    /// Raw (key, value) pairs of one group for pre-filling admin forms. The encrypted store password is
    /// returned as an empty string.
    /// </summary>
    Task<IReadOnlyDictionary<string, string>> GetGroupAsync(string group, CancellationToken ct = default);

    /// <summary>
    /// Save known keys only (keys in <see cref="SettingsDefaults"/>). Unknown keys and the store password key
    /// are ignored (use <see cref="SetSslCommerzStorePasswordAsync"/>). Invalidates the cache.
    /// Theme color values are validated with <see cref="ThemeTokens.IsSafeColor"/>.
    /// </summary>
    Task SaveAsync(IReadOnlyDictionary<string, string?> values, CancellationToken ct = default);

    /// <summary>Encrypts with Data Protection and stores. Empty string clears it.</summary>
    Task SetSslCommerzStorePasswordAsync(string? plainPassword, CancellationToken ct = default);

    /// <summary>Decrypted store password for server-side gateway calls only. Never send to a client or log it.</summary>
    Task<string?> GetSslCommerzStorePasswordAsync(CancellationToken ct = default);

    /// <summary>Insert any default rows that do not exist yet (seeding). Existing values are never overwritten.</summary>
    Task EnsureDefaultsAsync(CancellationToken ct = default);
}

/// <summary>Encrypts/decrypts secrets stored in settings (ASP.NET Data Protection).</summary>
public interface ISecretProtector
{
    string Protect(string plain);
    string? Unprotect(string? protectedValue);
}

/// <summary>Formats money using the configured currency (symbol, position, grouping, decimals) and language.</summary>
public interface IMoneyFormatter
{
    string Format(decimal amount, string? lang = null, string? currencyCode = null);
}
