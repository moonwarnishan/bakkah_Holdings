namespace BakkahHolding.Application.Interfaces;

/// <summary>
/// JSON-file localizer. Reads Resources/i18n/{culture}/{module}.json (flat "key": "text" objects, one file per
/// module so agents never conflict). Lookup order: current culture, then English, then the key itself.
/// Keys are namespaced by module, e.g. "shared.save", "payments.status.paid".
/// </summary>
public interface ILocalizer
{
    /// <summary>"en" or "bn".</summary>
    string Language { get; }
    bool IsBangla { get; }
    string this[string key] { get; }
    /// <summary>string.Format style placeholders: {0}, {1}.</summary>
    string Get(string key, params object?[] args);
    /// <summary>Text in a specific language ("en"/"bn") regardless of the current request: for emails and notifications whose
    /// recipient is not the person who triggered the action.</summary>
    string GetIn(string language, string key, params object?[] args);
    bool Exists(string key);
    /// <summary>Re-read every JSON file (called automatically when a file changes in Development).</summary>
    void Reload();
}
