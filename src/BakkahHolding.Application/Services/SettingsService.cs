using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Application.Services.SettingsCms;
using BakkahHolding.Domain.Entities;

namespace BakkahHolding.Application.Services;

public class SettingsService : ISettingsService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly ISlugService _slugService;
    private readonly ILogger<SettingsService> _logger;
    private readonly ISiteSettings? _siteSettings;
    private readonly ISecretProtector? _protector;

    public SettingsService(IUnitOfWork unitOfWork, ISlugService slugService, ILogger<SettingsService> logger, ISiteSettings? siteSettings = null, ISecretProtector? protector = null)
    {
        _protector = protector;
        _unitOfWork = unitOfWork;
        _slugService = slugService;
        _logger = logger;
        _siteSettings = siteSettings;
    }

    public async Task<List<Setting>> GetAllSettingsAsync()
    {
        // Secret rows (mail passwords) are never exposed to callers that render settings.
        return (await _unitOfWork.Settings.GetAllAsync())
            .Where(s => s.Key != "smtp_password" && s.Key != "imap_password")
            .ToList();
    }

    public async Task UpdateSettingsAsync(Dictionary<string, string> settings)
    {
        foreach (var item in settings)
        {
            var setting = await _unitOfWork.Settings.FirstOrDefaultAsync(s => s.Key == item.Key);
            if (setting != null)
            {
                setting.Value = item.Value;
                await _unitOfWork.Settings.UpdateAsync(setting);
            }
            else
            {
                await _unitOfWork.Settings.AddAsync(new Setting { Key = item.Key, Value = item.Value });
            }
        }

        await _unitOfWork.SaveChangesAsync();
    }

    public async Task<string?> GetSettingValueAsync(string key)
    {
        var setting = await _unitOfWork.Settings.FirstOrDefaultAsync(s => s.Key == key);
        return setting?.Value;
    }

    public async Task SaveSettingAsync(string key, string? value, string? group = null)
    {
        var setting = await _unitOfWork.Settings.FirstOrDefaultAsync(s => s.Key == key);
        if (setting != null)
        {
            setting.Value = value;
            await _unitOfWork.Settings.UpdateAsync(setting);
        }
        else
        {
            await _unitOfWork.Settings.AddAsync(new Setting { Key = key, Value = value, Group = group });
        }

        await _unitOfWork.SaveChangesAsync();
    }

    public async Task<PropertyTypesPageData> GetPropertyTypesPageDataAsync()
    {
        var types = await _unitOfWork.PropertyTypes.Query()
            .Include(t => t.PropertyMainType)
            .OrderBy(t => t.Name)
            .ToListAsync();

        var mainTypes = await _unitOfWork.PropertyMainTypes.Query()
            .OrderBy(m => m.SortOrder).ThenBy(m => m.Name)
            .ToListAsync();

        var propertyCounts = await _unitOfWork.Properties.Query()
            .Where(p => p.PropertyTypeId != null)
            .GroupBy(p => p.PropertyTypeId)
            .Select(g => new { TypeId = g.Key!.Value, Count = g.Count() })
            .ToDictionaryAsync(x => x.TypeId, x => x.Count);

        return new PropertyTypesPageData
        {
            Types = types,
            MainTypes = mainTypes,
            PropertyCounts = propertyCounts
        };
    }

    // Every lookup table below has a UNIQUE index on Slug. The original code derived the slug
    // from the name with no uniqueness check, so re-adding an existing (or soft-deleted) name
    // threw SqlException 2601 -> HTTP 500 on POST /Admin/Settings/AddPropertyType and friends.
    // Each Add* now validates the name, picks a free slug (soft-deleted rows included) and
    // converts a constraint race into a user-facing error.

    private static string? Clean(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();

    public async Task<LookupAddResult> AddPropertyTypeAsync(string name, int? mainTypeId, string? nameBn = null)
    {
        name = (name ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(name))
            return LookupAddResult.Fail("Please enter a name for the property type.");

        if (await _unitOfWork.PropertyTypes.AnyAsync(t => t.Name == name))
            return LookupAddResult.Fail($"A property type named '{name}' already exists.");

        if (mainTypeId.HasValue && !await _unitOfWork.PropertyMainTypes.AnyAsync(m => m.Id == mainTypeId.Value))
            mainTypeId = null;

        var slug = await _slugService.GenerateUniqueAsync(name,
            candidate => _unitOfWork.PropertyTypes.QueryIgnoreFilters().AnyAsync(t => t.Slug == candidate),
            fallback: "type");

        await _unitOfWork.PropertyTypes.AddAsync(new PropertyType { Name = name, NameBn = Clean(nameBn), Slug = slug, PropertyMainTypeId = mainTypeId });
        return await TrySaveLookupAsync("property type");
    }

    public async Task DeletePropertyTypeAsync(int id, string? deletedBy)
    {
        var type = await _unitOfWork.PropertyTypes.GetByIdAsync(id);
        if (type != null)
        {
            type.IsDeleted = true;
            type.DeletedAt = DateTime.UtcNow;
            type.DeletedBy = deletedBy;
            await _unitOfWork.PropertyTypes.UpdateAsync(type);
            await _unitOfWork.SaveChangesAsync();
        }
    }

    public async Task AssignPropertyTypeGroupAsync(int id, int? mainTypeId)
    {
        var type = await _unitOfWork.PropertyTypes.GetByIdAsync(id);
        if (type != null)
        {
            type.PropertyMainTypeId = mainTypeId;
            await _unitOfWork.PropertyTypes.UpdateAsync(type);
            await _unitOfWork.SaveChangesAsync();
        }
    }

    public async Task<LookupAddResult> AddPropertyMainTypeAsync(string name, string? nameBn = null)
    {
        name = (name ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(name))
            return LookupAddResult.Fail("Please enter a name for the property group.");

        if (await _unitOfWork.PropertyMainTypes.AnyAsync(m => m.Name == name))
            return LookupAddResult.Fail($"A property group named '{name}' already exists.");

        var slug = await _slugService.GenerateUniqueAsync(name,
            candidate => _unitOfWork.PropertyMainTypes.QueryIgnoreFilters().AnyAsync(m => m.Slug == candidate),
            fallback: "group");
        var maxSort = await _unitOfWork.PropertyMainTypes.Query().MaxAsync(m => (int?)m.SortOrder) ?? 0;
        await _unitOfWork.PropertyMainTypes.AddAsync(new PropertyMainType { Name = name, NameBn = Clean(nameBn), Slug = slug, SortOrder = maxSort + 1, IsActive = true });
        return await TrySaveLookupAsync("property group");
    }

    public async Task DeletePropertyMainTypeAsync(int id, string? deletedBy)
    {
        var mainType = await _unitOfWork.PropertyMainTypes.GetByIdAsync(id);
        if (mainType != null)
        {
            // Soft delete instead of hard delete; linked sub types keep their FK (set null on hard delete only)
            mainType.IsDeleted = true;
            mainType.DeletedAt = DateTime.UtcNow;
            mainType.DeletedBy = deletedBy;
            await _unitOfWork.PropertyMainTypes.UpdateAsync(mainType);
            await _unitOfWork.SaveChangesAsync();
        }
    }

    public async Task<List<PropertyCategory>> GetPropertyCategoriesAsync()
    {
        return await _unitOfWork.PropertyCategories.Query().OrderBy(c => c.Name).ToListAsync();
    }

    public async Task<LookupAddResult> AddPropertyCategoryAsync(string name, string? nameBn = null)
    {
        name = (name ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(name))
            return LookupAddResult.Fail("Please enter a name for the property category.");

        if (await _unitOfWork.PropertyCategories.AnyAsync(c => c.Name == name))
            return LookupAddResult.Fail($"A property category named '{name}' already exists.");

        var slug = await _slugService.GenerateUniqueAsync(name,
            candidate => _unitOfWork.PropertyCategories.QueryIgnoreFilters().AnyAsync(c => c.Slug == candidate),
            fallback: "category");
        await _unitOfWork.PropertyCategories.AddAsync(new PropertyCategory { Name = name, NameBn = Clean(nameBn), Slug = slug });
        return await TrySaveLookupAsync("property category");
    }

    public async Task DeletePropertyCategoryAsync(int id, string? deletedBy)
    {
        var category = await _unitOfWork.PropertyCategories.GetByIdAsync(id);
        if (category != null)
        {
            category.IsDeleted = true;
            category.DeletedAt = DateTime.UtcNow;
            category.DeletedBy = deletedBy;
            await _unitOfWork.PropertyCategories.UpdateAsync(category);
            await _unitOfWork.SaveChangesAsync();
        }
    }

    public async Task<List<BlogCategory>> GetBlogCategoriesAsync()
    {
        return await _unitOfWork.BlogCategories.Query().OrderBy(c => c.Name).ToListAsync();
    }

    public async Task<LookupAddResult> AddBlogCategoryAsync(string name)
    {
        name = (name ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(name))
            return LookupAddResult.Fail("Please enter a name for the blog category.");

        if (await _unitOfWork.BlogCategories.AnyAsync(c => c.Name == name))
            return LookupAddResult.Fail($"A blog category named '{name}' already exists.");

        var slug = await _slugService.GenerateUniqueAsync(name,
            candidate => _unitOfWork.BlogCategories.QueryIgnoreFilters().AnyAsync(c => c.Slug == candidate),
            fallback: "category");
        await _unitOfWork.BlogCategories.AddAsync(new BlogCategory { Name = name, Slug = slug });
        return await TrySaveLookupAsync("blog category");
    }

    /// <summary>
    /// Saves pending changes; a constraint violation (e.g. a race on the unique slug index) becomes a
    /// user-facing error instead of an unhandled exception / HTTP 500.
    /// </summary>
    private async Task<LookupAddResult> TrySaveLookupAsync(string what)
    {
        try
        {
            await _unitOfWork.SaveChangesAsync();
            return LookupAddResult.Ok();
        }
        catch (DbUpdateException ex)
        {
            _logger.LogError(ex, "Saving a new {What} failed", what);
            _unitOfWork.ClearTracking();
            return LookupAddResult.Fail($"The {what} could not be saved because a record with the same name or slug already exists.");
        }
    }

    public async Task DeleteBlogCategoryAsync(int id, string? deletedBy)
    {
        var category = await _unitOfWork.BlogCategories.GetByIdAsync(id);
        if (category != null)
        {
            category.IsDeleted = true;
            category.DeletedAt = DateTime.UtcNow;
            category.DeletedBy = deletedBy;
            await _unitOfWork.BlogCategories.UpdateAsync(category);
            await _unitOfWork.SaveChangesAsync();
        }
    }

    /// <summary>Encrypts any legacy plain-text SMTP/IMAP passwords still stored (transparent one-time migration).</summary>
    private async Task MigrateMailSecretsAsync()
    {
        if (_protector == null) return;
        foreach (var key in new[] { "smtp_password", "imap_password" })
        {
            if (await MailSecretCodec.MigrateAsync(_unitOfWork, _protector, key))
                _logger.LogInformation("Encrypted legacy plain-text {Key} setting", key);
        }
    }

    public async Task<SmtpSettingsDto> GetSmtpSettingsAsync()
    {
        await MigrateMailSecretsAsync();
        return new SmtpSettingsDto
        {
            Host = await GetSettingValueAsync("smtp_host"),
            Port = int.TryParse(await GetSettingValueAsync("smtp_port"), out var port) ? port : 587,
            Username = await GetSettingValueAsync("smtp_username"),
            // The password is never handed out: the form shows a "saved" placeholder instead.
            Password = null,
            HasPassword = !string.IsNullOrEmpty(await GetSettingValueAsync("smtp_password")),
            FromEmail = await GetSettingValueAsync("smtp_from_email"),
            FromName = await GetSettingValueAsync("smtp_from_name") ?? EmailBrandView.From(_siteSettings).Name,
            EnableSsl = (await GetSettingValueAsync("smtp_enable_ssl"))?.ToLower() != "false"
        };
    }

    public async Task SaveSmtpSettingsAsync(SmtpSettingsDto model)
    {
        await MigrateMailSecretsAsync();
        await SaveSetting("smtp_host", model.Host);
        await SaveSetting("smtp_port", model.Port.ToString());
        await SaveSetting("smtp_username", model.Username);
        // A blank password field keeps the stored one (the form never echoes it back). Stored encrypted.
        if (!string.IsNullOrEmpty(model.Password))
            await SaveSetting("smtp_password", ProtectSecret(model.Password));
        await SaveSetting("smtp_from_email", model.FromEmail);
        await SaveSetting("smtp_from_name", model.FromName);
        await SaveSetting("smtp_enable_ssl", model.EnableSsl.ToString().ToLower());

        await _unitOfWork.SaveChangesAsync();
    }

    private string ProtectSecret(string plain) =>
        _protector != null ? MailSecretCodec.Encrypt(_protector, plain) : plain;

    public async Task<ImapSettingsDto> GetImapSettingsAsync()
    {
        await MigrateMailSecretsAsync();
        var rows = await _unitOfWork.Settings.Query()
            .Where(s => s.Key.StartsWith("imap_"))
            .ToDictionaryAsync(s => s.Key, s => s.Value);

        // Raw values (no SMTP fallback) so the form shows what is actually stored.
        var dto = ContactInboxService.ReadImapSettings(key =>
            key.StartsWith("imap_") && rows.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v) ? v.Trim() : null);
        dto.HasPassword = !string.IsNullOrEmpty(dto.Password);
        dto.Password = null; // never rendered back to the browser
        return dto;
    }

    public async Task SaveImapSettingsAsync(ImapSettingsDto model)
    {
        await MigrateMailSecretsAsync();
        await SaveSetting("imap_enabled", model.Enabled.ToString().ToLower(), "imap");
        await SaveSetting("imap_host", model.Host, "imap");
        await SaveSetting("imap_port", model.Port.ToString(), "imap");
        await SaveSetting("imap_use_ssl", model.UseSsl.ToString().ToLower(), "imap");
        await SaveSetting("imap_username", model.Username, "imap");
        // A blank password field keeps the stored one (the form never echoes it back).
        if (!string.IsNullOrEmpty(model.Password))
            await SaveSetting("imap_password", ProtectSecret(model.Password), "imap");
        await SaveSetting("imap_folder", string.IsNullOrWhiteSpace(model.Folder) ? "INBOX" : model.Folder.Trim(), "imap");
        await SaveSetting("imap_lookback_days", Math.Clamp(model.LookbackDays, 1, 365).ToString(), "imap");

        await _unitOfWork.SaveChangesAsync();
    }

    public async Task<HeroMediaSettings> GetHeroMediaAsync()
    {
        var rows = await _unitOfWork.Settings.Query()
            .Where(s => s.Key.StartsWith("hero_"))
            .ToDictionaryAsync(s => s.Key, s => s.Value);

        string? Get(string key) => rows.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v) ? v.Trim() : null;

        var slides = new List<HeroSlide>();
        if (Get("hero_slides") is { } json)
        {
            try
            {
                slides = System.Text.Json.JsonSerializer.Deserialize<List<HeroSlide>>(json) ?? new();
                slides.RemoveAll(s => string.IsNullOrWhiteSpace(s.Image));
            }
            catch (System.Text.Json.JsonException)
            {
                slides = new();
            }
        }

        return new HeroMediaSettings
        {
            Mode = Get("hero_mode") is HeroMediaSettings.ModeSlideshow or HeroMediaSettings.ModeVideo
                ? Get("hero_mode")! : HeroMediaSettings.ModeImage,
            BackgroundImage = Get("hero_background_image"),
            Slides = slides,
            SlideIntervalSeconds = int.TryParse(Get("hero_slide_interval"), out var s) ? Math.Clamp(s, 3, 30) : 6,
            VideoPath = Get("hero_video"),
            VideoPoster = Get("hero_video_poster"),
            OverlayPercent = int.TryParse(Get("hero_overlay"), out var o) ? Math.Clamp(o, 0, 90) : 70,
            KenBurns = !string.Equals(Get("hero_kenburns"), "false", StringComparison.OrdinalIgnoreCase)
        };
    }

    public async Task SaveHeroMediaAsync(HeroMediaSettings model)
    {
        var mode = model.Mode is HeroMediaSettings.ModeSlideshow or HeroMediaSettings.ModeVideo
            ? model.Mode : HeroMediaSettings.ModeImage;

        await SaveSetting("hero_mode", mode, "hero");
        await SaveSetting("hero_background_image", model.BackgroundImage, "hero");
        await SaveSetting("hero_slides", System.Text.Json.JsonSerializer.Serialize(
            model.Slides.Where(s => !string.IsNullOrWhiteSpace(s.Image)).ToList()), "hero");
        await SaveSetting("hero_slide_interval", Math.Clamp(model.SlideIntervalSeconds, 3, 30).ToString(), "hero");
        await SaveSetting("hero_video", model.VideoPath, "hero");
        await SaveSetting("hero_video_poster", model.VideoPoster, "hero");
        await SaveSetting("hero_overlay", Math.Clamp(model.OverlayPercent, 0, 90).ToString(), "hero");
        await SaveSetting("hero_kenburns", model.KenBurns.ToString().ToLower(), "hero");

        await _unitOfWork.SaveChangesAsync();
    }

    private async Task SaveSetting(string key, string? value, string group = "smtp")
    {
        var setting = await _unitOfWork.Settings.FirstOrDefaultAsync(s => s.Key == key);
        if (setting != null)
        {
            setting.Value = value;
            await _unitOfWork.Settings.UpdateAsync(setting);
        }
        else
        {
            await _unitOfWork.Settings.AddAsync(new Setting { Key = key, Value = value, Group = group });
        }
    }
}
