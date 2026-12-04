using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;

namespace BakkahHolding.Web.Controllers;

// Public by design: anonymous visitors use this part of the site (no data of other users is exposed).
[Microsoft.AspNetCore.Authorization.AllowAnonymous]
public class AgentsController : Controller
{
    private ILocalizer Loc => HttpContext.RequestServices.GetRequiredService<ILocalizer>();

    private readonly IAgentService _agentService;
    private readonly IPropertyService _propertyService;
    private readonly ISeoService _seoService;

    public AgentsController(IAgentService agentService, IPropertyService propertyService, ISeoService seoService)
    {
        _agentService = agentService;
        _propertyService = propertyService;
        _seoService = seoService;
    }

    public async Task<IActionResult> Index()
    {
        var agents = await _agentService.GetAllAgentsAsync();

        // SEO
        ViewData["Seo"] = _seoService.GetPageSeo(
            Loc["public.agents.title"],
            Loc["public.seo.agentsDesc"]
        );

        // Collection page schema
        ViewData["CollectionSchema"] = _seoService.GenerateCollectionPageSchema(
            Loc["public.agents.title"],
            Loc["public.seo.agentsCollection"],
            agents.Count()
        );

        // Breadcrumb
        var breadcrumbs = new List<BreadcrumbItem>
        {
            new() { Name = Loc["public.nav.home"], Url = "/" },
            new() { Name = Loc["public.nav.agents"], Url = "/Agents" }
        };
        ViewData["BreadcrumbSchema"] = _seoService.GenerateBreadcrumbSchema(breadcrumbs);

        return View(agents);
    }

    public async Task<IActionResult> Details(int id)
    {
        var agent = await _agentService.GetAgentByIdAsync(id);
        if (agent == null)
            return NotFound();

        ViewBag.Properties = await _propertyService.GetPropertiesByAgentAsync(id);

        // SEO
        var agentSeoInput = new AgentSeoInput
        {
            Id = agent.Id,
            Name = agent.Name,
            Description = agent.Description,
            Photo = agent.Photo,
            Phone = agent.Phone,
            Email = agent.Email
        };
        ViewData["Seo"] = _seoService.GetAgentSeo(agentSeoInput);
        ViewData["PersonSchema"] = _seoService.GeneratePersonSchema(agentSeoInput);

        // Breadcrumb
        var breadcrumbs = new List<BreadcrumbItem>
        {
            new() { Name = Loc["public.nav.home"], Url = "/" },
            new() { Name = Loc["public.nav.agents"], Url = "/Agents" },
            new() { Name = agent.Name, Url = $"/Agents/Details/{agent.Id}" }
        };
        ViewData["BreadcrumbSchema"] = _seoService.GenerateBreadcrumbSchema(breadcrumbs);

        return View(agent);
    }

    public async Task<IActionResult> BySlug(string slug)
    {
        var agent = await _agentService.GetAgentBySlugAsync(slug);
        if (agent == null)
            return NotFound();

        ViewBag.Properties = await _propertyService.GetPropertiesByAgentAsync(agent.Id);

        // SEO
        var agentSeoInput = new AgentSeoInput
        {
            Id = agent.Id,
            Name = agent.Name,
            Description = agent.Description,
            Photo = agent.Photo,
            Phone = agent.Phone,
            Email = agent.Email
        };
        ViewData["Seo"] = _seoService.GetAgentSeo(agentSeoInput);
        ViewData["PersonSchema"] = _seoService.GeneratePersonSchema(agentSeoInput);

        // Breadcrumb
        var breadcrumbs = new List<BreadcrumbItem>
        {
            new() { Name = Loc["public.nav.home"], Url = "/" },
            new() { Name = Loc["public.nav.agents"], Url = "/Agents" },
            new() { Name = agent.Name, Url = $"/Agents/{agent.Slug}" }
        };
        ViewData["BreadcrumbSchema"] = _seoService.GenerateBreadcrumbSchema(breadcrumbs);

        return View("Details", agent);
    }
}
