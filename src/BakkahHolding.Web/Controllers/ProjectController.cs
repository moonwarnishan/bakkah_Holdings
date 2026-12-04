using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;

namespace BakkahHolding.Web.Controllers;

// Public by design: anonymous visitors use this part of the site (no data of other users is exposed).
[Microsoft.AspNetCore.Authorization.AllowAnonymous]
public class ProjectController : Controller
{
    private ILocalizer Loc => HttpContext.RequestServices.GetRequiredService<ILocalizer>();

    private readonly IProjectService _projectService;
    private readonly ISeoService _seoService;
    private readonly ISiteSettings _siteSettings;

    public ProjectController(IProjectService projectService, ISeoService seoService, ISiteSettings siteSettings)
    {
        _projectService = projectService;
        _seoService = seoService;
        _siteSettings = siteSettings;
    }

    public async Task<IActionResult> Index()
    {
        var projects = await _projectService.GetAllProjectsAsync();

        // SEO
        ViewData["Seo"] = _seoService.GetPageSeo(
            Loc["public.projects.title"],
            Loc["public.seo.projectsDesc"]
        );

        // Collection page schema
        ViewData["CollectionSchema"] = _seoService.GenerateCollectionPageSchema(
            Loc["public.projects.title"],
            Loc["public.seo.projectsCollection"],
            projects.Count()
        );

        // Breadcrumb
        var breadcrumbs = new List<BreadcrumbItem>
        {
            new() { Name = Loc["public.nav.home"], Url = "/" },
            new() { Name = Loc["public.nav.projects"], Url = "/Project" }
        };
        ViewData["BreadcrumbSchema"] = _seoService.GenerateBreadcrumbSchema(breadcrumbs);

        return View(projects);
    }

    public async Task<IActionResult> Details(int id)
    {
        var project = await _projectService.GetProjectByIdAsync(id);
        if (project == null)
            return NotFound();

        // SEO
        var projectSeoInput = new ProjectSeoInput
        {
            Id = project.Id,
            Name = project.Title,
            Description = project.Description,
            FeaturedImage = project.FeaturedImage,
            Location = project.Location,
            Status = project.Status
        };
        ViewData["Seo"] = _seoService.GetProjectSeo(projectSeoInput);

        var projectSchemaInput = new ProjectSchemaInput
        {
            Id = project.Id,
            Name = project.Title,
            Description = project.Description,
            FeaturedImage = project.FeaturedImage,
            Location = project.Location,
            Status = project.Status,
            Url = $"{BakkahHolding.Application.Services.SettingsCms.SiteBrand.BaseUrl(_siteSettings.Current)}/Project/Details/{project.Id}",
            CompletionDate = project.CompletionDate,
            TotalUnits = project.TotalUnits
        };
        ViewData["PageSchema"] = _seoService.GenerateProjectSchema(projectSchemaInput);

        // Breadcrumb
        var breadcrumbs = new List<BreadcrumbItem>
        {
            new() { Name = Loc["public.nav.home"], Url = "/" },
            new() { Name = Loc["public.nav.projects"], Url = "/Project" },
            new() { Name = project.Title, Url = $"/Project/Details/{project.Id}" }
        };
        ViewData["BreadcrumbSchema"] = _seoService.GenerateBreadcrumbSchema(breadcrumbs);

        return View(project);
    }

    public async Task<IActionResult> BySlug(string slug)
    {
        var project = await _projectService.GetProjectBySlugAsync(slug);
        if (project == null)
            return NotFound();

        // SEO
        var projectSeoInput = new ProjectSeoInput
        {
            Id = project.Id,
            Name = project.Title,
            Description = project.Description,
            FeaturedImage = project.FeaturedImage,
            Location = project.Location,
            Status = project.Status
        };
        ViewData["Seo"] = _seoService.GetProjectSeo(projectSeoInput);

        var projectSchemaInput = new ProjectSchemaInput
        {
            Id = project.Id,
            Name = project.Title,
            Description = project.Description,
            FeaturedImage = project.FeaturedImage,
            Location = project.Location,
            Status = project.Status,
            Url = $"{BakkahHolding.Application.Services.SettingsCms.SiteBrand.BaseUrl(_siteSettings.Current)}/Project/{project.Slug}",
            CompletionDate = project.CompletionDate,
            TotalUnits = project.TotalUnits
        };
        ViewData["PageSchema"] = _seoService.GenerateProjectSchema(projectSchemaInput);

        // Breadcrumb
        var breadcrumbs = new List<BreadcrumbItem>
        {
            new() { Name = Loc["public.nav.home"], Url = "/" },
            new() { Name = Loc["public.nav.projects"], Url = "/Project" },
            new() { Name = project.Title, Url = $"/Project/{project.Slug}" }
        };
        ViewData["BreadcrumbSchema"] = _seoService.GenerateBreadcrumbSchema(breadcrumbs);

        return View("Details", project);
    }
}
