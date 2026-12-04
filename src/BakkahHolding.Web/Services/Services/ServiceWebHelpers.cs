using System.Security.Claims;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using BakkahHolding.Application.Interfaces;

namespace BakkahHolding.Web.Marketplace;

/// <summary>M6 web helpers: localized validation messages, safe image upload, current user id.</summary>
public static class ServiceWebHelpers
{
    private const long MaxImageBytes = 5 * 1024 * 1024;
    private static readonly HashSet<string> AllowedExtensions = new(StringComparer.OrdinalIgnoreCase) { ".jpg", ".jpeg", ".png", ".webp", ".gif" };

    /// <summary>
    /// Annotation messages in the services view models are localization keys. Replace every error with its translated
    /// text; anything without a key (default framework messages) becomes the generic localized validation message.
    /// </summary>
    public static void LocalizeErrors(this ModelStateDictionary state, ILocalizer l)
    {
        foreach (var entry in state.Values)
        {
            if (entry.Errors.Count == 0) continue;
            var messages = entry.Errors
                .Select(e => !string.IsNullOrEmpty(e.ErrorMessage) && l.Exists(e.ErrorMessage) ? l[e.ErrorMessage] : l["services.val.invalid"])
                .Distinct()
                .ToList();
            entry.Errors.Clear();
            foreach (var m in messages) entry.Errors.Add(m);
        }
    }

    public static string? UserId(this ClaimsPrincipal user) => user.FindFirstValue(ClaimTypes.NameIdentifier);

    /// <summary>Uploads a catalog image. Returns (path, null) on success, (null, localized error) on failure, (null, null) when no file.</summary>
    public static async Task<(string? Path, string? Error)> UploadImageAsync(IImageService images, IFormFile? file, ILocalizer l)
    {
        if (file == null || file.Length == 0) return (null, null);
        if (file.Length > MaxImageBytes) return (null, l["services.val.imageSize"]);
        var ext = System.IO.Path.GetExtension(file.FileName);
        if (string.IsNullOrEmpty(ext) || !AllowedExtensions.Contains(ext)) return (null, l["services.val.imageType"]);

        var result = await images.UploadAndConvertToWebPAsync(file, "services", new ImageOptions { MaxWidth = 1600, Quality = 85 });
        return result.Success && !string.IsNullOrEmpty(result.ImagePath) ? (result.ImagePath, null) : (null, l["services.val.imageFailed"]);
    }
}
