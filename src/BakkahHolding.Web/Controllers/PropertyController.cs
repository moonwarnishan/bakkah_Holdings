using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Infrastructure.Data;
using BakkahHolding.Web.ViewModels;

namespace BakkahHolding.Web.Controllers;

// Public by design: anonymous visitors use this part of the site (no data of other users is exposed).
[Microsoft.AspNetCore.Authorization.AllowAnonymous]
public class PropertyController : Controller
{
    private ILocalizer Loc => HttpContext.RequestServices.GetRequiredService<ILocalizer>();

    private readonly IPropertyService _propertyService;
    private readonly IUnitOfWork _unitOfWork;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly ISeoService _seoService;

    public PropertyController(IPropertyService propertyService, IUnitOfWork unitOfWork, UserManager<ApplicationUser> userManager, ISeoService seoService)
    {
        _propertyService = propertyService;
        _unitOfWork = unitOfWork;
        _userManager = userManager;
        _seoService = seoService;
    }

    // SQL Server's DECIMAL(18,2) Price column cannot compare against anything larger than this;
    // bigger values (typed or sent by bots) raised an arithmetic-overflow SqlException -> HTTP 500.
    private const decimal MaxFilterPrice = 9_999_999_999_999_999.99m;

    public async Task<IActionResult> Index(PropertySearchViewModel model, int page = 1)
    {
        const int pageSize = 12;

        // "page" arrives as 0 when the query string holds a non-numeric or out-of-range value
        // (e.g. ?page=abc, ?page=-1, ?page=99999999999). That produced Skip(-12) -> SQL Server
        // "OFFSET clause may not be negative" -> HTTP 500 on /Property. Clamp instead of failing.
        if (page < 1) page = 1;

        model.MinPrice = SanitizePrice(model.MinPrice);
        model.MaxPrice = SanitizePrice(model.MaxPrice);
        model.Bedrooms = SanitizeCount(model.Bedrooms);
        model.Bathrooms = SanitizeCount(model.Bathrooms);
        if (model.MainTypeId is <= 0) model.MainTypeId = null;
        if (model.TypeId is <= 0) model.TypeId = null;
        if (model.CategoryId is <= 0) model.CategoryId = null;

        // Invalid query values should fall back to defaults, not render validation state.
        ModelState.Clear();

        model.CurrentPage = page;
        model.PageSize = pageSize;

        var result = await _propertyService.SearchPropertiesWithPaginationAsync(
            model.Keyword,
            model.MainTypeId,
            model.TypeId,
            model.CategoryId,
            model.MinPrice,
            model.MaxPrice,
            model.Bedrooms,
            model.Bathrooms,
            model.City,
            model.SortBy,
            page,
            pageSize);

        model.Properties = result.Properties;
        model.TotalCount = result.TotalCount;
        model.TotalPages = (int)Math.Ceiling(result.TotalCount / (double)pageSize);
        model.PropertyTypes = await _unitOfWork.PropertyTypes.FindAsync(t => t.IsActive);
        model.PropertyCategories = await _unitOfWork.PropertyCategories.FindAsync(c => c.IsActive);
        model.PropertyMainTypes = (await _unitOfWork.PropertyMainTypes.FindAsync(m => m.IsActive))
            .OrderBy(m => m.SortOrder).ThenBy(m => m.Name).ToList();

        return View(model);
    }

    private static decimal? SanitizePrice(decimal? value)
    {
        if (!value.HasValue || value <= 0 || value > MaxFilterPrice) return null;
        return value;
    }

    private static int? SanitizeCount(int? value)
    {
        if (!value.HasValue || value <= 0 || value > 100) return null;
        return value;
    }

    /// <summary>
    /// Old numeric URL (/Property/Details/8058). Kept so existing links, shares and search results
    /// keep working, but permanently redirected to the canonical slug URL.
    /// </summary>
    public async Task<IActionResult> Details(int id)
    {
        var property = await _propertyService.GetPropertyByIdAsync(id);
        if (property == null || !await CanViewAsync(property))
            return NotFound();

        if (!string.IsNullOrWhiteSpace(property.Slug))
            return RedirectToActionPermanent(nameof(BySlug), new { slug = property.Slug });

        return await RenderDetailsAsync(property);
    }

    /// <summary>Canonical property URL: /property/{slug}.</summary>
    [HttpGet("/property/{slug}")]
    public async Task<IActionResult> BySlug(string slug)
    {
        if (string.IsNullOrWhiteSpace(slug) || slug.Length > 300)
            return NotFound();
        // "/Property/Index" also matches this route; send it to the listing page
        if (string.Equals(slug, "index", StringComparison.OrdinalIgnoreCase))
            return RedirectToAction(nameof(Index), Request.Query.ToDictionary(q => q.Key, q => (object?)q.Value.ToString()));

        var property = await _propertyService.GetPropertyBySlugAsync(slug);
        if (property == null || !await CanViewAsync(property))
            return NotFound();

        return await RenderDetailsAsync(property);
    }

    private async Task<IActionResult> RenderDetailsAsync(BakkahHolding.Domain.Entities.Property property)
    {
        ViewBag.RelatedProperties = await _propertyService.GetSimilarPropertiesAsync(property.Id, property.City, property.PropertyTypeId, property.PropertyCategoryId, 3);
        await PopulateCreatorInfoForAdmin(property.CreatedByUserId);

        // Without this every listing reported the home page as its canonical URL / og:url
        var seoInput = new PropertySchemaInput
        {
            Id = property.Id,
            Slug = property.Slug,
            Title = property.Title,
            Description = property.Description,
            Address = property.Address,
            City = property.City,
            State = property.State,
            Price = property.Price,
            Bedrooms = property.Bedrooms ?? 0,
            Bathrooms = property.Bathrooms ?? 0,
            Area = property.Area,
            AreaUnit = property.AreaUnit,
            FeaturedImage = property.FeaturedImage,
            PropertyType = property.PropertyType?.Name,
            Category = property.PropertyCategory?.Name,
            AgentName = property.Agent?.Name,
            Latitude = property.Latitude,
            Longitude = property.Longitude
        };
        var seo = _seoService.GetPropertySeo(seoInput);
        if (!property.IsActive)
        {
            ViewBag.NotPublished = true;
            seo.Robots = "noindex, nofollow";
        }
        else
        {
            seoInput.Url = seo.CanonicalUrl;
            ViewData["PageSchema"] = _seoService.GeneratePropertySchema(seoInput);

            // Breadcrumb rich result: Home > Properties > {Area} > {Title}
            var breadcrumbs = new List<BreadcrumbItem>
            {
                new() { Name = Loc["public.nav.home"], Url = "/" },
                new() { Name = Loc["public.nav.properties"], Url = "/Property" }
            };
            if (!string.IsNullOrWhiteSpace(property.City))
                breadcrumbs.Add(new() { Name = property.City, Url = $"/Property?city={Uri.EscapeDataString(property.City)}" });
            breadcrumbs.Add(new() { Name = property.Title, Url = BakkahHolding.Application.Common.PropertyUrl.For(property) });
            ViewData["BreadcrumbSchema"] = _seoService.GenerateBreadcrumbSchema(breadcrumbs);
        }
        ViewData["Seo"] = seo;
        return View("Details", property);
    }

    /// <summary>Back-office staff (properties.view) may open unpublished listings and see creator info. Preloaded per request, never blocks.</summary>
    private bool CanSeeAllListings =>
        HttpContext.RequestServices.GetRequiredService<IPermissionService>().Has(User, Permissions.Properties.View);

    /// <summary>
    /// Published (approved, active) listings are public. A listing that is pending approval,
    /// rejected or switched off is only visible to admins and to its own owner — before this check
    /// anyone could walk through /Property/Details/1, 2, 3 ... and read unpublished listings.
    /// </summary>
    private async Task<bool> CanViewAsync(BakkahHolding.Domain.Entities.Property property)
    {
        if (property.IsActive) return true;
        if (User.Identity?.IsAuthenticated != true) return false;
        if (CanSeeAllListings) return true;

        var user = await _userManager.GetUserAsync(User);
        if (user == null) return false;
        if (property.CreatedByUserId == user.Id) return true;
        if (property.AgentId.HasValue && user.AgentProfileId == property.AgentId) return true;

        // agents created before AgentProfileId was stored are matched by e-mail
        if (property.AgentId.HasValue && !string.IsNullOrEmpty(user.Email))
        {
            var agent = await _unitOfWork.Agents.GetByIdAsync(property.AgentId.Value);
            if (agent != null && string.Equals(agent.Email, user.Email, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    private async Task PopulateCreatorInfoForAdmin(string? userId)
    {
        if (!CanSeeAllListings || string.IsNullOrEmpty(userId)) return;
        var user = await _userManager.FindByIdAsync(userId);
        if (user == null) return;
        ViewBag.CreatorName = $"{user.FirstName} {user.LastName}".Trim();
        ViewBag.CreatorEmail = user.Email;
        ViewBag.CreatorPhone = user.PhoneNumber;
        ViewBag.CreatorCreatedAt = user.CreatedAt;
    }
}
