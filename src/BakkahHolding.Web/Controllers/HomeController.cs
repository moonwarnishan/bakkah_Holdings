using System.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Web.ViewModels;

namespace BakkahHolding.Web.Controllers;

// Public by design: anonymous visitors use this part of the site (no data of other users is exposed).
[Microsoft.AspNetCore.Authorization.AllowAnonymous]
public class HomeController : Controller
{
    private readonly IPropertyService _propertyService;
    private readonly IAgentService _agentService;
    private readonly ITestimonialService _testimonialService;
    private readonly IBlogService _blogService;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IMemoryCache _cache;
    private readonly ISettingsService _settingsService;
    private readonly IWebHostEnvironment _environment;
    private readonly IServiceProvider _services;
    private readonly ILogger<HomeController> _logger;

    // The home page is the most requested URL and needs about a dozen queries to build. Its
    // content is identical for every visitor (the personalised header lives in the layout, not
    // in this model), so one assembled model is shared for a short time. Admin changes show up
    // within this window.
    private static readonly TimeSpan HomeCacheDuration = TimeSpan.FromSeconds(60);
    public const string HomeCacheKey = "home:index:viewmodel";

    public HomeController(
        IPropertyService propertyService,
        IAgentService agentService,
        ITestimonialService testimonialService,
        IBlogService blogService,
        IUnitOfWork unitOfWork,
        IMemoryCache cache,
        ISettingsService settingsService,
        IWebHostEnvironment environment,
        IServiceProvider services,
        ILogger<HomeController> logger)
    {
        _services = services;
        _logger = logger;
        _settingsService = settingsService;
        _environment = environment;
        _propertyService = propertyService;
        _agentService = agentService;
        _testimonialService = testimonialService;
        _blogService = blogService;
        _unitOfWork = unitOfWork;
        _cache = cache;
    }

    public async Task<IActionResult> Index()
    {
        var viewModel = await _cache.GetOrCreateAsync(HomeCacheKey, async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = HomeCacheDuration;
            entry.Size = 1;
            return await BuildHomeViewModelAsync();
        });

        return View(viewModel);
    }

    private async Task<HomeViewModel> BuildHomeViewModelAsync()
    {
        var featuredAreas = await _unitOfWork.FeaturedAreas.Query()
            .AsNoTracking()
            .Where(a => a.IsActive)
            .OrderBy(a => a.DisplayOrder)
            .ToListAsync();

        var publicAgents = (await _agentService.GetTopAgentsByListingsAsync(2)).ToList();

        // Never point the hero at a file that is not on disk (deleted, or lost in a deploy):
        // drop it so the built-in default image is shown instead of an empty banner.
        var hero = await _settingsService.GetHeroMediaAsync();
        if (!MediaExists(hero.BackgroundImage)) hero.BackgroundImage = null;
        hero.Slides = hero.Slides.Where(s => MediaExists(s.Image)).ToList();
        if (!MediaExists(hero.VideoPath)) hero.VideoPath = null;
        if (!MediaExists(hero.VideoPoster)) hero.VideoPoster = null;

        return new HomeViewModel
        {
            FeaturedProperties = (await _propertyService.GetFeaturedPropertiesAsync(6)).ToList(),
            LatestProperties = (await _propertyService.GetLatestPropertiesAsync(6)).ToList(),
            PropertyTypes = await _unitOfWork.PropertyTypes.Query().AsNoTracking()
                .Where(t => t.IsActive)
                .ToListAsync(),
            PropertyMainTypes = await _unitOfWork.PropertyMainTypes.Query().AsNoTracking()
                .Where(m => m.IsActive)
                .OrderBy(m => m.SortOrder).ThenBy(m => m.Name)
                .ToListAsync(),
            FeaturedAgents = publicAgents,
            Testimonials = (await _testimonialService.GetActiveTestimonialsAsync(5)).ToList(),
            LatestBlogs = (await _blogService.GetLatestBlogsAsync(3)).ToList(),
            FeaturedAreas = featuredAreas,
            TotalProperties = await _propertyService.GetPropertyCountAsync(),
            TotalAgents = await _agentService.GetAgentCountAsync(),
            HeroBackgroundImage = hero.BackgroundImage,
            Hero = hero,
            FeaturedServices = await TryAsync(async () =>
            {
                // Services (M6) and Team (M5) are optional modules: the home page works without them.
                var catalog = _services.GetService<IServiceCatalogService>();
                return catalog == null ? new List<ServiceItem>() : (await catalog.GetFeaturedItemsAsync(6)).ToList();
            }) ?? new List<ServiceItem>(),
            TeamPreview = await TryAsync(async () =>
            {
                var team = _services.GetService<ITeamService>();
                if (team == null) return new List<TeamMember>();
                var groups = await team.GetPublicTeamAsync();
                return groups.SelectMany(g => g.Members).Take(4).ToList();
            }) ?? new List<TeamMember>()
        };
    }

    private async Task<T?> TryAsync<T>(Func<Task<T>> factory) where T : class
    {
        try { return await factory(); }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Optional home page section could not be loaded");
            return null;
        }
    }

    private bool MediaExists(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        if (path.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || path.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return true;
        if (!path.StartsWith('/') || path.Contains("..")) return false;

        var relative = path.Split('?', '#')[0].TrimStart('/').Replace('/', Path.DirectorySeparatorChar);
        return System.IO.File.Exists(Path.Combine(_environment.WebRootPath, relative));
    }

    /// <summary>Friendly page for unknown URLs (wired up with UseStatusCodePagesWithReExecute in Program.cs).</summary>
    [Route("/not-found")]
    public IActionResult NotFoundPage(int? code)
    {
        // Other status codes (400, 403, 405 ...) keep their code and their previous empty body.
        if (code.HasValue && code != StatusCodes.Status404NotFound)
        {
            return StatusCode(code.Value);
        }

        Response.StatusCode = StatusCodes.Status404NotFound;
        return View();
    }

    public IActionResult Privacy()
    {
        return View();
    }

    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error()
    {
        return View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
    }
}

public class ErrorViewModel
{
    public string? RequestId { get; set; }
    public bool ShowRequestId => !string.IsNullOrEmpty(RequestId);
}
