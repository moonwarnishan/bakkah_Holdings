using System.Text.RegularExpressions;
using BakkahHolding.Application.Interfaces;

namespace BakkahHolding.Application.Services;

public class SlugService : ISlugService
{
    public string Slugify(string text)
    {
        var slug = (text ?? string.Empty).ToLower()
            .Replace(" ", "-")
            .Replace("'", "")
            .Replace("\"", "");
        return Regex.Replace(slug, @"[^a-z0-9\-]", "");
    }

    public async Task<string> GenerateUniqueAsync(string text, Func<string, Task<bool>> slugExistsAsync, string fallback = "item")
    {
        var baseSlug = Slugify(text);
        if (string.IsNullOrWhiteSpace(baseSlug))
        {
            baseSlug = fallback;
        }

        var slug = baseSlug;
        var suffix = 2;
        while (await slugExistsAsync(slug))
        {
            slug = $"{baseSlug}-{suffix++}";
        }

        return slug;
    }
}
