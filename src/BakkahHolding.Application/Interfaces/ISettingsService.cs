using BakkahHolding.Domain.Entities;

namespace BakkahHolding.Application.Interfaces;

public interface ISettingsService
{
    Task<List<Setting>> GetAllSettingsAsync();
    Task UpdateSettingsAsync(Dictionary<string, string> settings);
    Task<string?> GetSettingValueAsync(string key);
    Task SaveSettingAsync(string key, string? value, string? group = null);

    Task<PropertyTypesPageData> GetPropertyTypesPageDataAsync();
    Task<LookupAddResult> AddPropertyTypeAsync(string name, int? mainTypeId, string? nameBn = null);
    Task DeletePropertyTypeAsync(int id, string? deletedBy);
    Task AssignPropertyTypeGroupAsync(int id, int? mainTypeId);
    Task<LookupAddResult> AddPropertyMainTypeAsync(string name, string? nameBn = null);
    Task DeletePropertyMainTypeAsync(int id, string? deletedBy);

    Task<List<PropertyCategory>> GetPropertyCategoriesAsync();
    Task<LookupAddResult> AddPropertyCategoryAsync(string name, string? nameBn = null);
    Task DeletePropertyCategoryAsync(int id, string? deletedBy);

    Task<List<BlogCategory>> GetBlogCategoriesAsync();
    Task<LookupAddResult> AddBlogCategoryAsync(string name);
    Task DeleteBlogCategoryAsync(int id, string? deletedBy);

    Task<SmtpSettingsDto> GetSmtpSettingsAsync();
    Task SaveSmtpSettingsAsync(SmtpSettingsDto model);
    Task<ImapSettingsDto> GetImapSettingsAsync();
    Task SaveImapSettingsAsync(ImapSettingsDto model);

    // Home page hero: single image, slideshow or video (Admin -> Settings -> Hero)
    Task<HeroMediaSettings> GetHeroMediaAsync();
    Task SaveHeroMediaAsync(HeroMediaSettings model);
}

/// <summary>
/// Outcome of adding a property type / group / category or blog category.
/// <see cref="Error"/> is a user-facing message (duplicate name, empty name, constraint
/// violation) - these used to surface as unhandled SqlExceptions and HTTP 500s.
/// </summary>
public sealed record LookupAddResult(bool Success, string? Error = null)
{
    public static LookupAddResult Ok() => new(true);
    public static LookupAddResult Fail(string error) => new(false, error);
}

public class PropertyTypesPageData
{
    public List<PropertyType> Types { get; set; } = new();
    public List<PropertyMainType> MainTypes { get; set; } = new();
    public Dictionary<int, int> PropertyCounts { get; set; } = new();
}

public class SmtpSettingsDto
{
    public string? Host { get; set; }
    public int Port { get; set; } = 587;
    public string? Username { get; set; }
    /// <summary>Only used when saving. Blank keeps the stored password. Never filled when reading.</summary>
    public string? Password { get; set; }
    /// <summary>True when an SMTP password is stored (the password itself is never sent to the browser).</summary>
    public bool HasPassword { get; set; }
    public string? FromEmail { get; set; }
    public string? FromName { get; set; }
    public bool EnableSsl { get; set; } = true;
}
