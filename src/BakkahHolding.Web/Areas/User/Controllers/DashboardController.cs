using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Infrastructure.Data;
using BakkahHolding.Web.Security;

namespace BakkahHolding.Web.Areas.User.Controllers;

/// <summary>Customer / tenant / service provider home page, profile and favourites. Every action is permission protected.</summary>
[Area("User")]
public class DashboardController : Controller
{
    private readonly IUserDashboardService _userDashboardService;
    private readonly IDashboardStatsService _statsService;
    private readonly IViewPermission _permission;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly SignInManager<ApplicationUser> _signInManager;
    private readonly IWebHostEnvironment _environment;
    private readonly IImageService _imageService;
    private readonly ILocalizer _l;

    public DashboardController(
        IUserDashboardService userDashboardService,
        IDashboardStatsService statsService,
        IViewPermission permission,
        UserManager<ApplicationUser> userManager,
        SignInManager<ApplicationUser> signInManager,
        IWebHostEnvironment environment,
        IImageService imageService,
        ILocalizer localizer)
    {
        _userDashboardService = userDashboardService;
        _statsService = statsService;
        _permission = permission;
        _userManager = userManager;
        _signInManager = signInManager;
        _environment = environment;
        _imageService = imageService;
        _l = localizer;
    }

    private bool IsAjax => Request.Headers.XRequestedWith == "XMLHttpRequest";

    /// <summary>Returns JSON for AJAX callers and a TempData redirect to the profile otherwise.</summary>
    private IActionResult ProfileResult(bool success, string message, object? extra = null)
    {
        if (IsAjax)
            return Json(new { success, message, photoUrl = (extra as string) });
        TempData[success ? "Success" : "Error"] = message;
        return RedirectToAction(nameof(Profile));
    }

    [HttpGet]
    [HasPermission(Permissions.Customer.Dashboard)]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var user = await _userManager.GetUserAsync(User);
        if (user == null) return Challenge();

        var overview = await _userDashboardService.GetDashboardOverviewAsync();

        var model = new UserDashboardViewModel
        {
            User = user,
            FeaturedProperties = overview.FeaturedProperties,
            RecentBlogs = overview.RecentBlogs,
            Counts = await _userDashboardService.GetCountsAsync(user.Id, user.AgentProfileId)
        };

        // Always scoped to the signed-in user's id (never a posted id), so there is no IDOR surface.
        model.Commerce = await _statsService.GetCustomerCommerceAsync(user.Id, ct);
        return View(model);
    }

    [HttpGet]
    [HasPermission(Permissions.Customer.Profile)]
    public async Task<IActionResult> Profile()
    {
        var user = await _userManager.GetUserAsync(User);
        if (user == null) return Challenge();
        return View(user);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HasPermission(Permissions.Customer.Profile)]
    public async Task<IActionResult> UpdateProfile(string? firstName, string? lastName, string? phoneNumber)
    {
        var user = await _userManager.GetUserAsync(User);
        if (user == null) return ProfileResult(false, _l["dashboards.profile.userNotFound"]);

        firstName = firstName?.Trim();
        lastName = lastName?.Trim();
        phoneNumber = phoneNumber?.Trim();

        if (string.IsNullOrEmpty(firstName) || firstName.Length > 100 || (lastName?.Length ?? 0) > 100 || (phoneNumber?.Length ?? 0) > 30)
            return ProfileResult(false, _l["dashboards.profile.invalid"]);

        user.FirstName = firstName;
        user.LastName = lastName ?? string.Empty;
        user.PhoneNumber = string.IsNullOrEmpty(phoneNumber) ? null : phoneNumber;
        var result = await _userManager.UpdateAsync(user);
        if (!result.Succeeded)
            return ProfileResult(false, string.Join(" ", result.Errors.Select(e => e.Description)));

        return ProfileResult(true, _l["dashboards.profile.updated"]);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HasPermission(Permissions.Customer.Profile)]
    public async Task<IActionResult> UpdateProfilePhoto(IFormFile? photo)
    {
        var user = await _userManager.GetUserAsync(User);
        if (user == null) return ProfileResult(false, _l["dashboards.profile.userNotFound"]);

        if (photo == null || photo.Length == 0 || string.IsNullOrEmpty(photo.ContentType) ||
            !photo.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
            return ProfileResult(false, _l["dashboards.profile.photoInvalid"]);

        // Delete the old photo, then convert and save the new one as WebP.
        if (!string.IsNullOrEmpty(user.ProfilePhoto))
            await _imageService.DeleteImageAsync(user.ProfilePhoto);

        var uploadResult = await _imageService.UploadAndConvertToWebPAsync(photo, "profiles",
            new ImageOptions { MaxWidth = 600, MaxHeight = 600, Quality = 85 });
        if (!uploadResult.Success)
            return ProfileResult(false, uploadResult.ErrorMessage ?? _l["dashboards.profile.photoFailed"]);

        user.ProfilePhoto = uploadResult.ImagePath;
        await _userManager.UpdateAsync(user);
        return ProfileResult(true, _l["dashboards.profile.photoUpdated"], user.ProfilePhoto);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HasPermission(Permissions.Customer.Profile)]
    public async Task<IActionResult> ChangePassword(string? currentPassword, string? newPassword, string? confirmPassword)
    {
        var user = await _userManager.GetUserAsync(User);
        if (user == null) return ProfileResult(false, _l["dashboards.profile.userNotFound"]);

        if (string.IsNullOrEmpty(currentPassword) || string.IsNullOrEmpty(newPassword))
            return ProfileResult(false, _l["dashboards.profile.invalid"]);

        if (newPassword != confirmPassword)
            return ProfileResult(false, _l["dashboards.profile.passwordMismatch"]);

        var result = await _userManager.ChangePasswordAsync(user, currentPassword, newPassword);
        if (!result.Succeeded)
            return ProfileResult(false, string.Join(" ", result.Errors.Select(e => e.Description)));

        await _signInManager.RefreshSignInAsync(user);
        return ProfileResult(true, _l["dashboards.profile.passwordChanged"]);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [HasPermission(Permissions.Customer.Profile)]
    public async Task<IActionResult> RemoveProfilePhoto()
    {
        var user = await _userManager.GetUserAsync(User);
        if (user == null) return ProfileResult(false, _l["dashboards.profile.userNotFound"]);

        if (!string.IsNullOrEmpty(user.ProfilePhoto))
        {
            // Resolve the stored web path under wwwroot and refuse anything that escapes it.
            var webRoot = Path.GetFullPath(_environment.WebRootPath);
            var photoPath = Path.GetFullPath(Path.Combine(webRoot, user.ProfilePhoto.TrimStart('/', '\\')));
            if (photoPath.StartsWith(webRoot, StringComparison.OrdinalIgnoreCase) && System.IO.File.Exists(photoPath))
                System.IO.File.Delete(photoPath);

            user.ProfilePhoto = null;
            await _userManager.UpdateAsync(user);
        }

        return ProfileResult(true, _l["dashboards.profile.photoRemoved"]);
    }

    [HttpGet]
    [HasPermission(Permissions.Customer.Favorites)]
    public async Task<IActionResult> SavedProperties()
    {
        var userId = _userManager.GetUserId(User);
        if (string.IsNullOrEmpty(userId)) return Challenge();
        var savedProperties = await _userDashboardService.GetSavedPropertiesAsync(userId);
        return View(savedProperties);
    }

    [HttpGet]
    [HasPermission(Permissions.Customer.Messages)]
    public IActionResult Messages()
    {
        return View();
    }
}

public class UserDashboardViewModel
{
    public ApplicationUser User { get; set; } = null!;
    public List<BakkahHolding.Domain.Entities.Property> FeaturedProperties { get; set; } = new();
    public List<BakkahHolding.Domain.Entities.Blog> RecentBlogs { get; set; } = new();
    public UserDashboardCounts Counts { get; set; } = new();
    public CustomerCommerceStats Commerce { get; set; } = new();
}
