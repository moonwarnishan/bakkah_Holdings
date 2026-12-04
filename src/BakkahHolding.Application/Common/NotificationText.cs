namespace BakkahHolding.Application.Common;

/// <summary>
/// Notifications are stored as a translation key plus arguments ("key|arg1|arg2") and resolved at display time in the
/// viewer's language, so a Bangla owner never reads English written in the admin's language.
/// </summary>
public static class NotificationText
{
    public static string Make(string key, params string?[] args) =>
        key + string.Concat(args.Select(a => "|" + (a ?? string.Empty).Replace("|", "/")));

    public static string Resolve(Interfaces.ILocalizer l, string? stored)
    {
        if (string.IsNullOrEmpty(stored)) return string.Empty;
        var parts = stored.Split('|');
        return l.Exists(parts[0]) ? l.Get(parts[0], parts.Skip(1).Cast<object?>().ToArray()) : stored;
    }
}
