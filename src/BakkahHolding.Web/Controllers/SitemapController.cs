using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;
using System.Text;
using System.Xml.Linq;

namespace BakkahHolding.Web.Controllers;

// Sitemaps are rebuilt from full-table reads; crawlers hit them constantly. Cache the rendered
// XML server-side for an hour ([ResponseCache] alone only sets client headers).
[Microsoft.AspNetCore.OutputCaching.OutputCache(Duration = 3600)]
// Public by design: anonymous visitors use this part of the site (no data of other users is exposed).
[Microsoft.AspNetCore.Authorization.AllowAnonymous]
public class SitemapController : Controller
{
    private readonly ISitemapService _sitemapService;
    private readonly ISiteSettings _site;
    private readonly ITeamService _team;
    private readonly IServiceCatalogService _catalog;

    /// <summary>Public site address from Admin > Settings > Branding (no trailing slash).</summary>
    private string BaseUrl => BakkahHolding.Application.Services.SettingsCms.SiteBrand.BaseUrl(_site.Current);

    public SitemapController(ISitemapService sitemapService, ISiteSettings site, ITeamService team, IServiceCatalogService catalog)
    {
        _team = team;
        _catalog = catalog;
        _sitemapService = sitemapService;
        _site = site;
    }

    [HttpGet("/sitemap.xml")]
    [ResponseCache(Duration = 3600)]
    public async Task<IActionResult> Index()
    {
        var ns = XNamespace.Get("http://www.sitemaps.org/schemas/sitemap/0.9");

        var sitemapIndex = new XElement(ns + "sitemapindex",
            new XElement(ns + "sitemap",
                new XElement(ns + "loc", $"{BaseUrl}/sitemap-pages.xml"),
                new XElement(ns + "lastmod", DateTime.UtcNow.ToString("yyyy-MM-dd"))
            ),
            new XElement(ns + "sitemap",
                new XElement(ns + "loc", $"{BaseUrl}/sitemap-properties.xml"),
                new XElement(ns + "lastmod", DateTime.UtcNow.ToString("yyyy-MM-dd"))
            ),
            new XElement(ns + "sitemap",
                new XElement(ns + "loc", $"{BaseUrl}/sitemap-projects.xml"),
                new XElement(ns + "lastmod", DateTime.UtcNow.ToString("yyyy-MM-dd"))
            ),
            new XElement(ns + "sitemap",
                new XElement(ns + "loc", $"{BaseUrl}/sitemap-agents.xml"),
                new XElement(ns + "lastmod", DateTime.UtcNow.ToString("yyyy-MM-dd"))
            ),
            new XElement(ns + "sitemap",
                new XElement(ns + "loc", $"{BaseUrl}/sitemap-blog.xml"),
                new XElement(ns + "lastmod", DateTime.UtcNow.ToString("yyyy-MM-dd"))
            ),
            new XElement(ns + "sitemap",
                new XElement(ns + "loc", $"{BaseUrl}/sitemap-team.xml"),
                new XElement(ns + "lastmod", DateTime.UtcNow.ToString("yyyy-MM-dd"))
            ),
            new XElement(ns + "sitemap",
                new XElement(ns + "loc", $"{BaseUrl}/sitemap-services.xml"),
                new XElement(ns + "lastmod", DateTime.UtcNow.ToString("yyyy-MM-dd"))
            )
        );

        return Content(sitemapIndex.ToString(), "application/xml", Encoding.UTF8);
    }

    [HttpGet("/sitemap-pages.xml")]
    [ResponseCache(Duration = 3600)]
    public async Task<IActionResult> Pages()
    {
        var ns = XNamespace.Get("http://www.sitemaps.org/schemas/sitemap/0.9");

        var urls = new List<XElement>
        {
            CreateUrlElement(ns, $"{BaseUrl}/", "1.0", "daily"),
            CreateUrlElement(ns, $"{BaseUrl}/Property", "0.9", "daily"),
            CreateUrlElement(ns, $"{BaseUrl}/Agents", "0.8", "weekly"),
            CreateUrlElement(ns, $"{BaseUrl}/Blog", "0.8", "daily"),
            CreateUrlElement(ns, $"{BaseUrl}/Project", "0.7", "weekly"),
            CreateUrlElement(ns, $"{BaseUrl}/Contact", "0.6", "monthly"),
            CreateUrlElement(ns, $"{BaseUrl}/Page/About", "0.6", "monthly"),
            CreateUrlElement(ns, $"{BaseUrl}/FAQ", "0.5", "monthly"),
            CreateUrlElement(ns, $"{BaseUrl}/Career", "0.5", "weekly"),
            CreateUrlElement(ns, $"{BaseUrl}/Testimonial", "0.5", "monthly"),
            CreateUrlElement(ns, $"{BaseUrl}/team", "0.6", "monthly"),
            CreateUrlElement(ns, $"{BaseUrl}/services", "0.8", "weekly"),
        };

        // Add dynamic pages
        var slugs = await _sitemapService.GetActivePageSlugsAsync();
        foreach (var slug in slugs)
        {
            // "services" and "contact" are routed pages of their own; the CMS copies would be duplicate URLs.
            if (string.Equals(slug, "services", StringComparison.OrdinalIgnoreCase) || string.Equals(slug, "contact", StringComparison.OrdinalIgnoreCase)) continue;
            urls.Add(CreateUrlElement(ns, $"{BaseUrl}/Page/Show?slug={slug}", "0.5", "monthly"));
        }

        var sitemap = new XElement(ns + "urlset", urls);
        return Content(sitemap.ToString(), "application/xml", Encoding.UTF8);
    }

    [HttpGet("/sitemap-properties.xml")]
    [ResponseCache(Duration = 1800)]
    public async Task<IActionResult> Properties()
    {
        var ns = XNamespace.Get("http://www.sitemaps.org/schemas/sitemap/0.9");
        var imageNs = XNamespace.Get("http://www.google.com/schemas/sitemap-image/1.1");

        var properties = await _sitemapService.GetActivePropertiesAsync();

        var urls = new List<XElement>();

        foreach (var property in properties)
        {
            var urlElement = new XElement(ns + "url",
                new XElement(ns + "loc", $"{BaseUrl}{BakkahHolding.Application.Common.PropertyUrl.For(property.Id, property.Slug)}"),
                new XElement(ns + "lastmod", property.LastMod.ToString("yyyy-MM-dd")),
                new XElement(ns + "changefreq", "weekly"),
                new XElement(ns + "priority", "0.8")
            );

            if (!string.IsNullOrEmpty(property.FeaturedImage))
            {
                urlElement.Add(new XElement(imageNs + "image",
                    new XElement(imageNs + "loc", $"{BaseUrl}{property.FeaturedImage}"),
                    new XElement(imageNs + "title", property.Title)
                ));
            }

            urls.Add(urlElement);
        }

        var sitemap = new XElement(ns + "urlset",
            new XAttribute(XNamespace.Xmlns + "image", imageNs),
            urls);

        return Content(sitemap.ToString(), "application/xml", Encoding.UTF8);
    }

    [HttpGet("/sitemap-agents.xml")]
    [ResponseCache(Duration = 3600)]
    public async Task<IActionResult> Agents()
    {
        var ns = XNamespace.Get("http://www.sitemaps.org/schemas/sitemap/0.9");
        var imageNs = XNamespace.Get("http://www.google.com/schemas/sitemap-image/1.1");

        var agents = await _sitemapService.GetActiveAgentsAsync();

        var urls = new List<XElement>();

        foreach (var agent in agents)
        {
            var urlElement = new XElement(ns + "url",
                new XElement(ns + "loc", $"{BaseUrl}/Agents/Details/{agent.Id}"),
                new XElement(ns + "lastmod", agent.LastMod.ToString("yyyy-MM-dd")),
                new XElement(ns + "changefreq", "monthly"),
                new XElement(ns + "priority", "0.6")
            );

            if (!string.IsNullOrEmpty(agent.Photo))
            {
                urlElement.Add(new XElement(imageNs + "image",
                    new XElement(imageNs + "loc", $"{BaseUrl}{agent.Photo}"),
                    new XElement(imageNs + "title", agent.Name)
                ));
            }

            urls.Add(urlElement);
        }

        var sitemap = new XElement(ns + "urlset",
            new XAttribute(XNamespace.Xmlns + "image", imageNs),
            urls);

        return Content(sitemap.ToString(), "application/xml", Encoding.UTF8);
    }

    [HttpGet("/sitemap-projects.xml")]
    [ResponseCache(Duration = 3600)]
    public async Task<IActionResult> Projects()
    {
        var ns = XNamespace.Get("http://www.sitemaps.org/schemas/sitemap/0.9");
        var imageNs = XNamespace.Get("http://www.google.com/schemas/sitemap-image/1.1");

        var projects = await _sitemapService.GetActiveProjectsAsync();

        var urls = new List<XElement>();

        foreach (var project in projects)
        {
            var urlElement = new XElement(ns + "url",
                new XElement(ns + "loc", $"{BaseUrl}/Project/Details/{project.Id}"),
                new XElement(ns + "lastmod", project.LastMod.ToString("yyyy-MM-dd")),
                new XElement(ns + "changefreq", "weekly"),
                new XElement(ns + "priority", "0.7")
            );

            if (!string.IsNullOrEmpty(project.FeaturedImage))
            {
                urlElement.Add(new XElement(imageNs + "image",
                    new XElement(imageNs + "loc", $"{BaseUrl}{project.FeaturedImage}"),
                    new XElement(imageNs + "title", project.Title)
                ));
            }

            urls.Add(urlElement);
        }

        var sitemap = new XElement(ns + "urlset",
            new XAttribute(XNamespace.Xmlns + "image", imageNs),
            urls);

        return Content(sitemap.ToString(), "application/xml", Encoding.UTF8);
    }

    [HttpGet("/sitemap-blog.xml")]
    [ResponseCache(Duration = 1800)]
    public async Task<IActionResult> Blog()
    {
        var ns = XNamespace.Get("http://www.sitemaps.org/schemas/sitemap/0.9");
        var imageNs = XNamespace.Get("http://www.google.com/schemas/sitemap-image/1.1");

        var blogs = await _sitemapService.GetPublishedBlogsAsync();

        var urls = new List<XElement>();

        foreach (var blog in blogs)
        {
            var urlElement = new XElement(ns + "url",
                new XElement(ns + "loc", $"{BaseUrl}/Blog/Details/{blog.Slug}"),
                new XElement(ns + "lastmod", blog.LastMod?.ToString("yyyy-MM-dd") ?? DateTime.UtcNow.ToString("yyyy-MM-dd")),
                new XElement(ns + "changefreq", "monthly"),
                new XElement(ns + "priority", "0.7")
            );

            if (!string.IsNullOrEmpty(blog.FeaturedImage))
            {
                urlElement.Add(new XElement(imageNs + "image",
                    new XElement(imageNs + "loc", $"{BaseUrl}{blog.FeaturedImage}"),
                    new XElement(imageNs + "title", blog.Title)
                ));
            }

            urls.Add(urlElement);
        }

        var sitemap = new XElement(ns + "urlset",
            new XAttribute(XNamespace.Xmlns + "image", imageNs),
            urls);

        return Content(sitemap.ToString(), "application/xml", Encoding.UTF8);
    }

    [HttpGet("/sitemap-team.xml")]
    [ResponseCache(Duration = 3600)]
    public async Task<IActionResult> Team(CancellationToken ct)
    {
        var ns = XNamespace.Get("http://www.sitemaps.org/schemas/sitemap/0.9");
        var groups = await _team.GetPublicTeamAsync(ct);
        var urls = new List<XElement> { CreateUrlElement(ns, $"{BaseUrl}/team", "0.6", "monthly") };
        foreach (var member in groups.SelectMany(g => g.Members).Where(m => m.IsActive).DistinctBy(m => m.Slug))
            urls.Add(CreateUrlElement(ns, $"{BaseUrl}/team/{Uri.EscapeDataString(member.Slug)}", "0.5", "monthly"));
        return Content(new XElement(ns + "urlset", urls).ToString(), "application/xml", Encoding.UTF8);
    }

    [HttpGet("/sitemap-services.xml")]
    [ResponseCache(Duration = 3600)]
    public async Task<IActionResult> ServiceCatalog(CancellationToken ct)
    {
        var ns = XNamespace.Get("http://www.sitemaps.org/schemas/sitemap/0.9");
        var categories = await _catalog.GetActiveCategoriesAsync(ct);
        var urls = new List<XElement> { CreateUrlElement(ns, $"{BaseUrl}/services", "0.8", "weekly") };
        foreach (var category in categories)
        {
            urls.Add(CreateUrlElement(ns, $"{BaseUrl}/services/{Uri.EscapeDataString(category.Slug)}", "0.7", "weekly"));
            foreach (var item in category.Items.Where(i => i.IsActive))
                urls.Add(CreateUrlElement(ns, $"{BaseUrl}/services/{Uri.EscapeDataString(category.Slug)}/{Uri.EscapeDataString(item.Slug)}", "0.7", "weekly"));
        }
        return Content(new XElement(ns + "urlset", urls).ToString(), "application/xml", Encoding.UTF8);
    }

    /// <summary>robots.txt is generated so the Sitemap line follows the configured site address (no hardcoded domain).</summary>
    [HttpGet("/robots.txt")]
    [ResponseCache(Duration = 3600)]
    public IActionResult Robots()
    {
        var sb = new StringBuilder();
        sb.Append("# Robots.txt\n\nUser-agent: *\nAllow: /\n\n");
        sb.Append("# Private areas\nDisallow: /Admin/\nDisallow: /User/\nDisallow: /Agent/\nDisallow: /Account/\nDisallow: /Identity/\nDisallow: /api/\nDisallow: /payment/\n\n");
        sb.Append($"Sitemap: {BaseUrl}/sitemap.xml\n\nCrawl-delay: 1\n");
        return Content(sb.ToString(), "text/plain", Encoding.UTF8);
    }

    private static XElement CreateUrlElement(XNamespace ns, string loc, string priority, string changefreq)
    {
        return new XElement(ns + "url",
            new XElement(ns + "loc", loc),
            new XElement(ns + "lastmod", DateTime.UtcNow.ToString("yyyy-MM-dd")),
            new XElement(ns + "changefreq", changefreq),
            new XElement(ns + "priority", priority)
        );
    }
}
