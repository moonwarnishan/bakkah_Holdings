using System.Collections.Concurrent;

namespace BakkahHolding.Web.Services;

/// <summary>
/// Picks the image URL for a property card: the 640px "thumb_" version when it exists on disk,
/// otherwise the full image (up to 1920px). A listing page shows 12 cards, so serving thumbnails
/// cuts several MB per page on mobile.
/// Existence is cached (found: for good; missing: re-checked after a few minutes, so thumbnails
/// produced by <see cref="ThumbnailBackfillService"/> are picked up without a restart).
/// </summary>
public static class CardImage
{
    public const string Placeholder = "/images/property-placeholder.jpg";

    private static readonly ConcurrentDictionary<string, DateTime> MissingUntil = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, bool> Found = new(StringComparer.OrdinalIgnoreCase);
    private static readonly TimeSpan RecheckMissingAfter = TimeSpan.FromMinutes(5);

    public static string Url(string? imagePath, IWebHostEnvironment env)
    {
        if (string.IsNullOrWhiteSpace(imagePath)) return Placeholder;
        if (!imagePath.StartsWith("/images/", StringComparison.OrdinalIgnoreCase)) return imagePath;

        var slash = imagePath.LastIndexOf('/');
        var thumbUrl = imagePath[..(slash + 1)] + "thumb_" + imagePath[(slash + 1)..];

        if (Found.ContainsKey(thumbUrl)) return thumbUrl;
        if (MissingUntil.TryGetValue(thumbUrl, out var until) && until > DateTime.UtcNow) return imagePath;

        var full = Path.Combine(env.WebRootPath, thumbUrl.TrimStart('/').Replace('/', Path.DirectorySeparatorChar));
        if (File.Exists(full))
        {
            Found[thumbUrl] = true;
            MissingUntil.TryRemove(thumbUrl, out _);
            return thumbUrl;
        }

        // Bounded so a bot requesting thousands of listings can't grow the cache without limit.
        if (MissingUntil.Count > 20_000) MissingUntil.Clear();
        MissingUntil[thumbUrl] = DateTime.UtcNow + RecheckMissingAfter;
        return imagePath;
    }
}
