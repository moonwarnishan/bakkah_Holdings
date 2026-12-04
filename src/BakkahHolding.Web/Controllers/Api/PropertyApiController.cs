using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Infrastructure.Data;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Web.Security;

namespace BakkahHolding.Web.Controllers.Api;

[ApiController]
[Route("api/property")]
public class PropertyApiController : ControllerBase
{
    private readonly IPropertyService _propertyService;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IMoneyFormatter _money;
    private readonly ILocalizer _l;

    public PropertyApiController(IPropertyService propertyService, UserManager<ApplicationUser> userManager, IMoneyFormatter money, ILocalizer localizer)
    {
        _money = money;
        _l = localizer;
        _propertyService = propertyService;
        _userManager = userManager;
    }

    [HttpPost("toggle-favorite/{propertyId}")]
    [ValidateAntiForgeryToken]
    [HasPermission(Permissions.Customer.Favorites)]
    public async Task<IActionResult> ToggleFavorite(int propertyId)
    {
        var userId = _userManager.GetUserId(User);
        if (string.IsNullOrEmpty(userId))
        {
            return Unauthorized(new { success = false, message = _l["public.api.loginRequired"] });
        }

        var result = await _propertyService.ToggleFavoriteAsync(userId, propertyId);
        if (!result.Success)
        {
            return NotFound(new { success = false, message = result.Message });
        }

        return Ok(new { success = true, isFavorited = result.IsFavorited, message = result.Message });
    }

    [Microsoft.AspNetCore.Authorization.AllowAnonymous] // public data
    [HttpGet("is-favorite/{propertyId}")]
    public async Task<IActionResult> IsFavorite(int propertyId)
    {
        var userId = _userManager.GetUserId(User);
        if (string.IsNullOrEmpty(userId))
        {
            return Ok(new { isFavorited = false });
        }

        var isFavorited = await _propertyService.IsFavoritedAsync(userId, propertyId);

        return Ok(new { isFavorited });
    }

    [HttpGet("favorites")]
    [HasPermission(Permissions.Customer.Favorites)]
    public async Task<IActionResult> GetFavorites()
    {
        var userId = _userManager.GetUserId(User);
        if (string.IsNullOrEmpty(userId))
        {
            return Unauthorized(new { success = false, message = _l["public.api.loginRequired"] });
        }

        var favoritePropertyIds = await _propertyService.GetFavoritePropertyIdsAsync(userId);

        return Ok(new { success = true, propertyIds = favoritePropertyIds });
    }

    [Microsoft.AspNetCore.Authorization.AllowAnonymous] // public data
    [HttpGet("share-info/{propertyId}")]
    public async Task<IActionResult> GetShareInfo(int propertyId)
    {
        var property = await _propertyService.GetShareInfoAsync(propertyId);

        if (property == null)
        {
            return NotFound(new { success = false, message = _l["shared.error.notFound"] });
        }

        var baseUrl = $"{Request.Scheme}://{Request.Host}";
        var propertyUrl = $"{baseUrl}{BakkahHolding.Application.Common.PropertyUrl.For(property.Id, property.Slug)}";

        return Ok(new
        {
            success = true,
            title = property.Title,
            url = propertyUrl,
            image = property.FeaturedImage != null ? $"{baseUrl}{property.FeaturedImage}" : null,
            description = $"{property.Title} - {property.Address}, {property.City} - {_money.Format(property.Price)}"
        });
    }

    /// <summary>Full side-by-side data for the compare panel: /api/property/compare?ids=1,2,3 (max 4).</summary>
    [Microsoft.AspNetCore.Authorization.AllowAnonymous] // public data
    [HttpGet("compare")]
    public async Task<IActionResult> Compare([FromQuery] string? ids)
    {
        var list = (ids ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(s => int.TryParse(s.Trim(), out var n) ? n : 0).Where(n => n > 0).Distinct().Take(4).ToList();
        if (list.Count == 0) return Ok(new { success = true, properties = Array.Empty<object>() });

        var properties = await _propertyService.GetCompareAsync(list);
        return Ok(new { success = true, properties });
    }
    [Microsoft.AspNetCore.Authorization.AllowAnonymous] // public data
    [HttpGet("search")]
    // Free-text search is the most expensive anonymous query on the site. Results are not
    // user-specific, so identical queries within a minute share one database round trip.
    [Microsoft.AspNetCore.OutputCaching.OutputCache(Duration = 60, VaryByQueryKeys = new[] { "*" })]
    public async Task<IActionResult> Search(
        string? keyword = null,
        int? mainTypeId = null,
        int? typeId = null,
        int? categoryId = null,
        decimal? minPrice = null,
        decimal? maxPrice = null,
        int? bedrooms = null,
        int? bathrooms = null,
        string? city = null,
        string? sortBy = null,
        int page = 1,
        int pageSize = 12)
    {
        var result = await _propertyService.SearchPropertiesForApiAsync(
            keyword, mainTypeId, typeId, categoryId, minPrice, maxPrice,
            bedrooms, bathrooms, city, sortBy, page, pageSize);

        return Ok(new
        {
            success = true,
            count = result.Properties.Count,
            totalCount = result.TotalCount,
            currentPage = result.CurrentPage,
            pageSize = result.PageSize,
            totalPages = result.TotalPages,
            properties = result.Properties
        });
    }
}
