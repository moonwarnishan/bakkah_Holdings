using System.Text.RegularExpressions;

namespace BakkahHolding.Application.Common;

/// <summary>
/// Validation for URLs that users type in (property video / virtual-tour links).
/// Anything that is not a plain http(s) address is rejected, so a value like
/// "javascript:..." can never end up in an href or iframe src.
/// </summary>
public static class SafeUrl
{
    private static readonly Regex YouTubeId = new(
        @"^(?:https?://)?(?:www\.|m\.)?(?:youtube\.com/(?:watch\?(?:.*&)?v=|embed/|shorts/|live/)|youtube-nocookie\.com/embed/|youtu\.be/)([A-Za-z0-9_-]{11})",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex VimeoId = new(
        @"^(?:https?://)?(?:www\.|player\.)?vimeo\.com/(?:video/)?(\d{5,12})",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>The URL when it is an absolute http(s) address, otherwise null.</summary>
    public static string? HttpOrNull(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        url = url.Trim();
        if (url.Length > 1000) return null;
        return Uri.TryCreate(url, UriKind.Absolute, out var uri)
               && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp)
               && !string.IsNullOrEmpty(uri.Host)
            ? uri.AbsoluteUri
            : null;
    }

    /// <summary>
    /// An embeddable player URL for a YouTube or Vimeo link (any common link form), or null.
    /// Only these two hosts are ever placed in an iframe on the property page.
    /// </summary>
    public static string? VideoEmbedOrNull(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        url = url.Trim();

        var yt = YouTubeId.Match(url);
        if (yt.Success) return $"https://www.youtube-nocookie.com/embed/{yt.Groups[1].Value}";

        var vimeo = VimeoId.Match(url);
        if (vimeo.Success) return $"https://player.vimeo.com/video/{vimeo.Groups[1].Value}";

        return null;
    }
}
