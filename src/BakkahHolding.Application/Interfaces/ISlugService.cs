namespace BakkahHolding.Application.Interfaces;

public interface ISlugService
{
    /// <summary>Lowercases, replaces spaces with hyphens, strips punctuation/diacritics-unsafe characters.</summary>
    string Slugify(string text);

    /// <summary>
    /// Slugifies <paramref name="text"/> and appends -2, -3, ... until <paramref name="slugExistsAsync"/>
    /// reports the candidate is free. Falls back to <paramref name="fallback"/> when the slugified text
    /// is empty (e.g. a title made entirely of punctuation).
    /// </summary>
    Task<string> GenerateUniqueAsync(string text, Func<string, Task<bool>> slugExistsAsync, string fallback = "item");
}
