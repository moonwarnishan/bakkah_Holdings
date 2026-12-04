using BakkahHolding.Web.Security;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;

namespace BakkahHolding.Web.Areas.Admin.Controllers;

[Area(AppConstants.Areas.Admin)]

public class SettingsController : Controller
{
    private readonly ISettingsService _settingsService;
    private readonly IEmailService _emailService;
    private readonly IImageService _imageService;
    private readonly IContactInboxService _inboxService;
    private readonly IMemoryCache _cache;
    private readonly ILocalizer _l;

    public SettingsController(ISettingsService settingsService, IEmailService emailService, IImageService imageService, IContactInboxService inboxService, IMemoryCache cache, ILocalizer localizer)
    {
        _cache = cache;
        _l = localizer;
        _settingsService = settingsService;
        _emailService = emailService;
        _imageService = imageService;
        _inboxService = inboxService;
    }

    private static readonly string[] ListingSettingKeys =
    {
        "user_property_limit", "auto_approve_user_properties", "agent_property_limit", "auto_approve_agent_properties"
    };

    [HasPermission(Permissions.Settings.Lookups)]
    public async Task<IActionResult> Index()
    {
        var settings = await _settingsService.GetAllSettingsAsync();
        return View(settings);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HasPermission(Permissions.Settings.Lookups)]
    public async Task<IActionResult> Update(Dictionary<string, string> settings)
    {
        // Only the listing rules below may be written here. Site settings (name, contact, theme, payment, ...) have
        // their own validated screens, and an open key/value writer would let a crafted post overwrite any of them.
        var clean = new Dictionary<string, string>();
        foreach (var key in ListingSettingKeys)
        {
            if (!settings.TryGetValue(key, out var value)) continue;
            value = (value ?? string.Empty).Trim();
            if (key.EndsWith("_limit", StringComparison.Ordinal))
            {
                if (!int.TryParse(value, out var limit) || limit < 0 || limit > 100000)
                {
                    TempData["Error"] = _l["settings.err.invalidNumber"];
                    return RedirectToAction(nameof(Index));
                }
                value = limit.ToString(System.Globalization.CultureInfo.InvariantCulture);
            }
            else
            {
                value = string.Equals(value, "true", StringComparison.OrdinalIgnoreCase) ? "true" : "false";
            }
            clean[key] = value;
        }

        await _settingsService.UpdateSettingsAsync(clean);
        TempData["Success"] = _l["settings.saved"];
        return RedirectToAction(nameof(Index));
    }

    [HasPermission(Permissions.Settings.Lookups)]
    public async Task<IActionResult> PropertyTypes()
    {
        var data = await _settingsService.GetPropertyTypesPageDataAsync();
        ViewBag.MainTypes = data.MainTypes;
        ViewBag.PropertyCounts = data.PropertyCounts;
        return View(data.Types);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HasPermission(Permissions.Settings.Lookups)]
    public async Task<IActionResult> AddPropertyType(string name, int? mainTypeId, string? nameBn)
    {
        var result = await _settingsService.AddPropertyTypeAsync(name, mainTypeId, nameBn);
        SetLookupResultMessage(result, _l["settings.msg.propertyTypeAdded"]);
        return RedirectToAction(nameof(PropertyTypes));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HasPermission(Permissions.Settings.Lookups)]
    public async Task<IActionResult> DeletePropertyType(int id)
    {
        await _settingsService.DeletePropertyTypeAsync(id, User.Identity?.Name);
        TempData["Success"] = _l["settings.msg.propertyTypeDeleted"];
        return RedirectToAction(nameof(PropertyTypes));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HasPermission(Permissions.Settings.Lookups)]
    public async Task<IActionResult> AssignPropertyTypeGroup(int id, int? mainTypeId)
    {
        await _settingsService.AssignPropertyTypeGroupAsync(id, mainTypeId);
        TempData["Success"] = _l["settings.msg.propertyTypeGroupUpdated"];
        return RedirectToAction(nameof(PropertyTypes));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HasPermission(Permissions.Settings.Lookups)]
    public async Task<IActionResult> AddPropertyMainType(string name, string? nameBn)
    {
        var result = await _settingsService.AddPropertyMainTypeAsync(name, nameBn);
        SetLookupResultMessage(result, _l["settings.msg.propertyGroupAdded"]);
        return RedirectToAction(nameof(PropertyTypes));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HasPermission(Permissions.Settings.Lookups)]
    public async Task<IActionResult> DeletePropertyMainType(int id)
    {
        await _settingsService.DeletePropertyMainTypeAsync(id, User.Identity?.Name);
        TempData["Success"] = _l["settings.msg.propertyGroupDeleted"];
        return RedirectToAction(nameof(PropertyTypes));
    }

    [HasPermission(Permissions.Settings.Lookups)]
    public async Task<IActionResult> PropertyCategories()
    {
        var categories = await _settingsService.GetPropertyCategoriesAsync();
        return View(categories);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HasPermission(Permissions.Settings.Lookups)]
    public async Task<IActionResult> AddPropertyCategory(string name, string? nameBn)
    {
        var result = await _settingsService.AddPropertyCategoryAsync(name, nameBn);
        SetLookupResultMessage(result, _l["settings.msg.propertyCategoryAdded"]);
        return RedirectToAction(nameof(PropertyCategories));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HasPermission(Permissions.Settings.Lookups)]
    public async Task<IActionResult> DeletePropertyCategory(int id)
    {
        await _settingsService.DeletePropertyCategoryAsync(id, User.Identity?.Name);
        TempData["Success"] = _l["settings.msg.propertyCategoryDeleted"];
        return RedirectToAction(nameof(PropertyCategories));
    }

    [HasPermission(Permissions.Settings.Lookups)]
    public async Task<IActionResult> BlogCategories()
    {
        var categories = await _settingsService.GetBlogCategoriesAsync();
        return View(categories);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HasPermission(Permissions.Settings.Lookups)]
    public async Task<IActionResult> AddBlogCategory(string name)
    {
        var result = await _settingsService.AddBlogCategoryAsync(name);
        SetLookupResultMessage(result, _l["settings.msg.blogCategoryAdded"]);
        return RedirectToAction(nameof(BlogCategories));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HasPermission(Permissions.Settings.Lookups)]
    public async Task<IActionResult> DeleteBlogCategory(int id)
    {
        await _settingsService.DeleteBlogCategoryAsync(id, User.Identity?.Name);
        TempData["Success"] = _l["settings.msg.blogCategoryDeleted"];
        return RedirectToAction(nameof(BlogCategories));
    }

    // SMTP Settings
    [HasPermission(Permissions.Settings.Email)]
    public async Task<IActionResult> Smtp()
    {
        var dto = await _settingsService.GetSmtpSettingsAsync();
        var smtpSettings = new SmtpSettingsViewModel
        {
            Host = dto.Host,
            Port = dto.Port,
            Username = dto.Username,
            Password = null, // never rendered back; the view shows a "saved" placeholder
            HasPassword = dto.HasPassword,
            FromEmail = dto.FromEmail,
            FromName = dto.FromName,
            EnableSsl = dto.EnableSsl
        };

        ViewBag.IsConfigured = await _emailService.IsSmtpConfiguredAsync();
        ViewBag.Imap = await _settingsService.GetImapSettingsAsync();
        return View(smtpSettings);
    }

    // Incoming mail (IMAP): lets the site read visitors' email answers to contact replies.
    [HttpPost]
    [ValidateAntiForgeryToken]
    [HasPermission(Permissions.Settings.Email)]
    public async Task<IActionResult> Imap(ImapSettingsDto model)
    {
        await _settingsService.SaveImapSettingsAsync(model);
        TempData["Success"] = _l["settings.msg.imapSaved"];
        return RedirectToAction(nameof(Smtp));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HasPermission(Permissions.Settings.Email)]
    public async Task<IActionResult> TestImap()
    {
        var result = await _inboxService.SyncAsync(HttpContext.RequestAborted);
        if (!result.Enabled)
            TempData["Error"] = _l["settings.msg.imapEnableFirst"];
        else if (!result.Success)
            TempData["Error"] = _l.Get("settings.msg.imapError", result.Error);
        else
            TempData["Success"] = _l.Get("settings.msg.imapOk", result.Imported);
        return RedirectToAction(nameof(Smtp));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HasPermission(Permissions.Settings.Email)]
    public async Task<IActionResult> Smtp(SmtpSettingsViewModel model)
    {
        if (ModelState.IsValid)
        {
            await _settingsService.SaveSmtpSettingsAsync(new SmtpSettingsDto
            {
                Host = model.Host,
                Port = model.Port,
                Username = model.Username,
                Password = model.Password,
                FromEmail = model.FromEmail,
                FromName = model.FromName,
                EnableSsl = model.EnableSsl
            });
            TempData["Success"] = _l["settings.msg.smtpSaved"];
            return RedirectToAction(nameof(Smtp));
        }

        model.Password = null;
        model.HasPassword = (await _settingsService.GetSmtpSettingsAsync()).HasPassword;
        ViewBag.IsConfigured = await _emailService.IsSmtpConfiguredAsync();
        ViewBag.Imap = await _settingsService.GetImapSettingsAsync();
        return View(model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HasPermission(Permissions.Settings.Email)]
    public async Task<IActionResult> TestSmtp()
    {
        var error = await _emailService.TestSmtpConnectionAsync();
        if (error == null)
        {
            TempData["Success"] = _l["settings.msg.smtpTestOk"];
        }
        else
        {
            TempData["Error"] = _l.Get("settings.msg.smtpError", error);
        }
        return RedirectToAction(nameof(Smtp));
    }

    // ---------------------------------------------------------------- Home page hero

    private const int MaxHeroSlides = 10;
    private const long MaxHeroVideoBytes = 80L * 1024 * 1024;
    private static readonly ImageOptions HeroImageOptions = new() { MaxWidth = 2400, Quality = 82 };

    [HasPermission(Permissions.Settings.Branding)]
    public async Task<IActionResult> HeroSettings()
    {
        return View(await _settingsService.GetHeroMediaAsync());
    }

    /// <summary>Display mode, overlay darkness, slide timing, zoom effect.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    [HasPermission(Permissions.Settings.Branding)]
    public async Task<IActionResult> HeroDisplay(string mode, int overlayPercent, int slideIntervalSeconds, bool kenBurns)
    {
        var hero = await _settingsService.GetHeroMediaAsync();
        hero.Mode = mode;
        hero.OverlayPercent = overlayPercent;
        hero.SlideIntervalSeconds = slideIntervalSeconds;
        hero.KenBurns = kenBurns;
        await SaveHeroAsync(hero);

        TempData["Success"] = hero.EffectiveMode == hero.Mode
            ? _l["settings.msg.heroDisplaySaved"]
            : _l[hero.Mode == HeroMediaSettings.ModeVideo ? "settings.msg.heroFallbackVideo" : "settings.msg.heroFallbackSlides"];;
        return RedirectToAction(nameof(HeroSettings));
    }

    /// <summary>Single background image (also the fallback for the other modes).</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    [HasPermission(Permissions.Settings.Branding)]
    public async Task<IActionResult> HeroSettings(IFormFile? heroImage)
    {
        if (heroImage == null || heroImage.Length == 0)
        {
            TempData["Error"] = _l["settings.msg.selectImage"];
            return RedirectToAction(nameof(HeroSettings));
        }

        var result = await _imageService.UploadAndConvertToWebPAsync(heroImage, "hero", HeroImageOptions);
        if (!result.Success)
        {
            TempData["Error"] = result.ErrorMessage ?? _l["settings.msg.uploadFailed"];
            return RedirectToAction(nameof(HeroSettings));
        }

        var hero = await _settingsService.GetHeroMediaAsync();
        hero.BackgroundImage = result.ImagePath;
        await SaveHeroAsync(hero);

        TempData["Success"] = _l["settings.msg.heroImageUpdated"];
        return RedirectToAction(nameof(HeroSettings));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    // 100 MB per request is the site-wide limit (Program.cs and web.config requestFiltering).
    [HasPermission(Permissions.Settings.Branding)]
    public async Task<IActionResult> HeroSlidesUpload(List<IFormFile> slides)
    {
        var hero = await _settingsService.GetHeroMediaAsync();
        var files = (slides ?? new()).Where(f => f.Length > 0).ToList();
        if (files.Count == 0)
        {
            TempData["Error"] = _l["settings.msg.chooseImages"];
            return RedirectToAction(nameof(HeroSettings));
        }

        var added = 0;
        var failed = new List<string>();
        foreach (var file in files)
        {
            if (hero.Slides.Count >= MaxHeroSlides)
            {
                failed.Add(_l.Get("settings.msg.slideLimit", file.FileName, MaxHeroSlides));
                continue;
            }

            var result = await _imageService.UploadAndConvertToWebPAsync(file, "hero", HeroImageOptions);
            if (result.Success && result.ImagePath != null)
            {
                hero.Slides.Add(new HeroSlide { Image = result.ImagePath });
                added++;
            }
            else
            {
                failed.Add(_l.Get("settings.msg.slideInvalid", file.FileName, result.ErrorMessage ?? _l["settings.msg.notValidImage"]));
            }
        }

        if (added > 0)
        {
            await SaveHeroAsync(hero);
            TempData["Success"] = _l.Get("settings.msg.slidesAdded", added);
        }
        if (failed.Count > 0)
        {
            TempData["Error"] = _l["settings.msg.notAdded"] + " " + string.Join("; ", failed);
        }
        return RedirectToAction(nameof(HeroSettings));
    }

    /// <summary>Captions, links, order and removal of slides.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    [HasPermission(Permissions.Settings.Branding)]
    public async Task<IActionResult> HeroSlidesSave(List<HeroSlideForm> slides)
    {
        var hero = await _settingsService.GetHeroMediaAsync();
        var known = hero.Slides.Select(s => s.Image).ToHashSet(StringComparer.OrdinalIgnoreCase);

        var kept = new List<HeroSlide>();
        foreach (var row in (slides ?? new()).Where(r => known.Contains(r.Image)).OrderBy(r => r.Order))
        {
            if (row.Remove)
            {
                await _imageService.DeleteImageAsync(row.Image);
                continue;
            }

            kept.Add(new HeroSlide
            {
                Image = row.Image,
                Caption = string.IsNullOrWhiteSpace(row.Caption) ? null : row.Caption.Trim()[..Math.Min(row.Caption.Trim().Length, 120)],
                Link = SafeLink(row.Link)
            });
        }

        hero.Slides = kept;
        await SaveHeroAsync(hero);
        TempData["Success"] = _l["settings.msg.slidesSaved"];
        return RedirectToAction(nameof(HeroSettings));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HasPermission(Permissions.Settings.Branding)]
    public async Task<IActionResult> HeroVideoUpload(IFormFile? video, IFormFile? poster,
        [FromServices] IWebHostEnvironment environment)
    {
        var hero = await _settingsService.GetHeroMediaAsync();
        var messages = new List<string>();

        if (video != null && video.Length > 0)
        {
            var (path, error) = await SaveHeroVideoAsync(video, environment);
            if (error != null)
            {
                TempData["Error"] = error;
                return RedirectToAction(nameof(HeroSettings));
            }

            DeleteHeroVideo(hero.VideoPath, environment);
            hero.VideoPath = path;
            messages.Add(_l["settings.msg.videoUploaded"]);
        }

        if (poster != null && poster.Length > 0)
        {
            var result = await _imageService.UploadAndConvertToWebPAsync(poster, "hero", HeroImageOptions);
            if (!result.Success)
            {
                TempData["Error"] = result.ErrorMessage ?? _l["settings.msg.posterFailed"];
                return RedirectToAction(nameof(HeroSettings));
            }

            if (!string.IsNullOrEmpty(hero.VideoPoster)) await _imageService.DeleteImageAsync(hero.VideoPoster);
            hero.VideoPoster = result.ImagePath;
            messages.Add(_l["settings.msg.posterUploaded"]);
        }

        if (messages.Count == 0)
        {
            TempData["Error"] = _l["settings.msg.chooseVideo"];
            return RedirectToAction(nameof(HeroSettings));
        }

        await SaveHeroAsync(hero);
        TempData["Success"] = string.Join(" ", messages);
        return RedirectToAction(nameof(HeroSettings));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HasPermission(Permissions.Settings.Branding)]
    public async Task<IActionResult> HeroVideoRemove([FromServices] IWebHostEnvironment environment)
    {
        var hero = await _settingsService.GetHeroMediaAsync();
        DeleteHeroVideo(hero.VideoPath, environment);
        if (!string.IsNullOrEmpty(hero.VideoPoster)) await _imageService.DeleteImageAsync(hero.VideoPoster);
        hero.VideoPath = null;
        hero.VideoPoster = null;
        await SaveHeroAsync(hero);

        TempData["Success"] = _l["settings.msg.videoRemoved"];
        return RedirectToAction(nameof(HeroSettings));
    }

    private async Task SaveHeroAsync(HeroMediaSettings hero)
    {
        await _settingsService.SaveHeroMediaAsync(hero);
        // The home page view model is cached for a minute; show the change right away.
        _cache.Remove(BakkahHolding.Web.Controllers.HomeController.HomeCacheKey);
    }

    /// <summary>Only site-relative paths or http(s) URLs are accepted as slide links.</summary>
    private static string? SafeLink(string? link)
    {
        if (string.IsNullOrWhiteSpace(link)) return null;
        link = link.Trim();
        if (link.StartsWith('/') && !link.StartsWith("//")) return link;
        return Uri.TryCreate(link, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp)
            ? uri.ToString() : null;
    }

    private async Task<(string? Path, string? Error)> SaveHeroVideoAsync(IFormFile file, IWebHostEnvironment environment)
    {
        if (file.Length > MaxHeroVideoBytes)
            return (null, _l.Get("settings.msg.videoTooLarge", file.Length / 1024 / 1024, MaxHeroVideoBytes / 1024 / 1024));

        var extension = Path.GetExtension(file.FileName).ToLowerInvariant();
        if (extension is not (".mp4" or ".webm"))
            return (null, _l["settings.msg.videoType"]);

        // Check the file really is the format its name claims (MP4: "ftyp" box at byte 4; WebM: EBML header).
        var header = new byte[12];
        await using (var peek = file.OpenReadStream())
        {
            var read = await peek.ReadAsync(header);
            var isMp4 = read >= 8 && header[4] == (byte)'f' && header[5] == (byte)'t' && header[6] == (byte)'y' && header[7] == (byte)'p';
            var isWebm = read >= 4 && header[0] == 0x1A && header[1] == 0x45 && header[2] == 0xDF && header[3] == 0xA3;
            if ((extension == ".mp4" && !isMp4) || (extension == ".webm" && !isWebm))
                return (null, _l["settings.msg.videoInvalid"]);
        }

        var folder = Path.Combine(environment.WebRootPath, "images", "hero", "videos");
        Directory.CreateDirectory(folder);
        var fileName = $"{Guid.NewGuid():N}{extension}";
        await using (var target = System.IO.File.Create(Path.Combine(folder, fileName)))
        {
            await file.CopyToAsync(target);
        }

        return ($"/images/hero/videos/{fileName}", null);
    }

    private static void DeleteHeroVideo(string? path, IWebHostEnvironment environment)
    {
        if (string.IsNullOrEmpty(path) || !path.StartsWith("/images/hero/videos/", StringComparison.OrdinalIgnoreCase)) return;
        var full = Path.GetFullPath(Path.Combine(environment.WebRootPath, path.TrimStart('/').Replace('/', Path.DirectorySeparatorChar)));
        var root = Path.GetFullPath(Path.Combine(environment.WebRootPath, "images", "hero", "videos"));
        if (full.StartsWith(root, StringComparison.OrdinalIgnoreCase) && System.IO.File.Exists(full))
        {
            System.IO.File.Delete(full);
        }
    }

    private void SetLookupResultMessage(LookupAddResult result, string successMessage)
    {
        if (result.Success)
        {
            TempData["Success"] = successMessage;
        }
        else
        {
            TempData["Error"] = result.Error;
        }
    }
}

public class HeroSlideForm
{
    public string Image { get; set; } = string.Empty;
    public string? Caption { get; set; }
    public string? Link { get; set; }
    public int Order { get; set; }
    public bool Remove { get; set; }
}

public class SmtpSettingsViewModel
{
    public string? Host { get; set; }
    public int Port { get; set; } = 587;
    public string? Username { get; set; }
    /// <summary>Write-only. Blank keeps the stored password.</summary>
    public string? Password { get; set; }
    public bool HasPassword { get; set; }
    public string? FromEmail { get; set; }
    public string? FromName { get; set; }
    public bool EnableSsl { get; set; } = true;
}
