using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using BakkahHolding.Application.Interfaces;

namespace BakkahHolding.Web.Localization;

/// <summary>
/// Loads Resources/i18n/{culture}/{module}.json (flat key/value). One file per module so parallel work never
/// conflicts. Singleton; in Development it re-reads files when they change.
/// </summary>
public sealed class LocalizationStore
{
    public static readonly string[] SupportedCultures = { "en", "bn" };

    private readonly string _root;
    private readonly bool _watch;
    private readonly ILogger<LocalizationStore> _logger;
    private readonly object _lock = new();
    private volatile Dictionary<string, Dictionary<string, string>> _data = new();
    private long _stamp = -1;
    private long _lastCheckTicks;

    public LocalizationStore(IWebHostEnvironment env, ILogger<LocalizationStore> logger)
    {
        _root = Path.Combine(env.ContentRootPath, "Resources", "i18n");
        _watch = env.IsDevelopment();
        _logger = logger;
        Reload();
    }

    /// <summary>For tests: load from an explicit folder.</summary>
    public LocalizationStore(string root, ILogger<LocalizationStore> logger)
    {
        _root = root;
        _watch = false;
        _logger = logger;
        Reload();
    }

    public void Reload()
    {
        lock (_lock)
        {
            var result = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var culture in SupportedCultures)
            {
                var map = new Dictionary<string, string>(StringComparer.Ordinal);
                var dir = Path.Combine(_root, culture);
                if (Directory.Exists(dir))
                {
                    foreach (var file in Directory.EnumerateFiles(dir, "*.json").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                    {
                        try
                        {
                            using var stream = File.OpenRead(file);
                            var items = JsonSerializer.Deserialize<Dictionary<string, string>>(stream,
                                new JsonSerializerOptions { ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
                            if (items == null) continue;
                            foreach (var (k, v) in items) map[k] = v;
                        }
                        catch (Exception ex) when (ex is JsonException or IOException)
                        {
                            _logger.LogError(ex, "Could not read localization file {File}", file);
                        }
                    }
                }
                result[culture] = map;
            }
            _data = result;
            _stamp = ComputeStamp();
        }
    }

    private long ComputeStamp()
    {
        if (!Directory.Exists(_root)) return 0;
        long max = 0;
        foreach (var f in Directory.EnumerateFiles(_root, "*.json", SearchOption.AllDirectories))
            max = Math.Max(max, File.GetLastWriteTimeUtc(f).Ticks);
        return max;
    }

    private void EnsureFresh()
    {
        if (!_watch) return;
        var now = Environment.TickCount64;
        if (now - Interlocked.Read(ref _lastCheckTicks) < 2000) return;
        Interlocked.Exchange(ref _lastCheckTicks, now);
        if (ComputeStamp() != _stamp) Reload();
    }

    public bool TryGet(string culture, string key, out string value)
    {
        EnsureFresh();
        if (_data.TryGetValue(culture, out var map) && map.TryGetValue(key, out var v) && !string.IsNullOrEmpty(v))
        {
            value = v;
            return true;
        }
        value = "";
        return false;
    }

    /// <summary>Current culture, then English, then the key itself.</summary>
    public string Resolve(string culture, string key)
    {
        if (TryGet(culture, key, out var v)) return v;
        if (!culture.Equals("en", StringComparison.OrdinalIgnoreCase) && TryGet("en", key, out v)) return v;
        return key;
    }

    public IEnumerable<string> Keys(string culture) =>
        _data.TryGetValue(culture, out var map) ? map.Keys : Enumerable.Empty<string>();
}

/// <summary>Request-scoped view of the store for the current UI culture.</summary>
public sealed class RequestLocalizer : ILocalizer
{
    private readonly LocalizationStore _store;

    public RequestLocalizer(LocalizationStore store) => _store = store;

    public string Language
    {
        get
        {
            var two = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
            return two.Equals("bn", StringComparison.OrdinalIgnoreCase) ? "bn" : "en";
        }
    }

    public bool IsBangla => Language == "bn";

    public string this[string key] => _store.Resolve(Language, key);

    public string Get(string key, params object?[] args)
    {
        var text = _store.Resolve(Language, key);
        if (args == null || args.Length == 0) return text;
        try { return string.Format(CultureInfo.CurrentCulture, text, args); }
        catch (FormatException) { return text; }
    }

    public string GetIn(string language, string key, params object?[] args)
    {
        var lang = string.Equals(language, "bn", StringComparison.OrdinalIgnoreCase) ? "bn" : "en";
        var text = _store.Resolve(lang, key);
        if (args == null || args.Length == 0) return text;
        try { return string.Format(lang == "bn" ? CultureInfo.GetCultureInfo("bn-BD") : CultureInfo.GetCultureInfo("en-US"), text, args); }
        catch (FormatException) { return text; }
    }

    public bool Exists(string key) => _store.TryGet(Language, key, out _) || _store.TryGet("en", key, out _);

    public void Reload() => _store.Reload();
}
