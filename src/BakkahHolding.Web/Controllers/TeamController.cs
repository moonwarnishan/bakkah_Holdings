using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;

namespace BakkahHolding.Web.Controllers;

/// <summary>Public Team / Board pages. Anonymous on purpose: public marketing content.</summary>
[AllowAnonymous]
public class TeamController : Controller
{
    private static readonly JsonSerializerOptions JsonLd = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly ITeamService _team;
    private readonly ISeoService _seo;
    private readonly ISiteSettings _settings;
    private readonly ILocalizer _l;

    public TeamController(ITeamService team, ISeoService seo, ISiteSettings settings, ILocalizer localizer)
    {
        _team = team;
        _seo = seo;
        _settings = settings;
        _l = localizer;
    }

    [HttpGet("team")]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var groups = await _team.GetPublicTeamAsync(ct);
        var site = _settings.Current;
        var siteName = site.Branding.SiteName.Get(_l.Language);
        var baseUrl = site.Branding.WebsiteUrl.TrimEnd('/');

        var title = _l["team.public.title"];
        var seo = _seo.GetPageSeo(title, _l.Get("team.public.metaDescription", siteName), $"{Request.PathBase}{Request.Path}", null);
        seo.Language = _l.Language;
        ViewData["Seo"] = seo;
        ViewData["Title"] = title;

        var count = groups.Sum(g => g.Members.Count);
        ViewData["CollectionSchema"] = _seo.GenerateCollectionPageSchema(
            _l["team.public.title"], _l.Get("team.public.metaDescription", siteName), count);
        ViewData["BreadcrumbSchema"] = _seo.GenerateBreadcrumbSchema(new List<BreadcrumbItem>
        {
            new() { Name = _l["team.public.home"], Url = baseUrl + "/" },
            new() { Name = _l["team.public.title"], Url = baseUrl + "/team" }
        });

        return View(groups);
    }

    [HttpGet("team/{slug}")]
    public async Task<IActionResult> Profile(string slug, CancellationToken ct)
    {
        var member = await _team.GetPublicMemberBySlugAsync(slug, ct);
        if (member == null) return NotFound();
        // One canonical URL per profile (slugs are case-insensitive in lookups).
        if (!string.Equals(slug, member.Slug, StringComparison.Ordinal))
            return RedirectToActionPermanent(nameof(Profile), new { slug = member.Slug });

        var lang = _l.Language;
        var site = _settings.Current;
        var siteName = site.Branding.SiteName.Get(lang);
        var baseUrl = site.Branding.WebsiteUrl.TrimEnd('/');
        var name = member.Name(lang);
        var role = member.Role(lang) ?? string.Empty;
        var profileUrl = $"{baseUrl}/team/{member.Slug}";

        var title = $"{name} | {_l["team.public.title"]}";
        var description = string.IsNullOrWhiteSpace(role)
            ? name
            : _l.Get("team.public.profileMeta", name, role, siteName);
        var seo = _seo.GetPageSeo(title, description, $"{Request.PathBase}{Request.Path}", member.Photo);
        seo.Language = lang;
        seo.OgType = "profile";
        ViewData["Seo"] = seo;
        ViewData["Title"] = title;

        var sameAs = new List<string>();
        if (!string.IsNullOrWhiteSpace(member.LinkedIn)) sameAs.Add(member.LinkedIn!);

        var person = new Dictionary<string, object?>
        {
            ["@context"] = "https://schema.org",
            ["@type"] = "Person",
            ["@id"] = profileUrl,
            ["url"] = profileUrl,
            ["name"] = name,
            ["jobTitle"] = string.IsNullOrWhiteSpace(role) ? null : role,
            ["image"] = string.IsNullOrEmpty(member.Photo) ? null : baseUrl + member.Photo,
            ["email"] = string.IsNullOrWhiteSpace(member.Email) ? null : member.Email,
            ["worksFor"] = new Dictionary<string, object?>
            {
                ["@type"] = "Organization",
                ["name"] = siteName,
                ["url"] = baseUrl
            },
            ["sameAs"] = sameAs.Count == 0 ? null : sameAs
        };
        ViewData["PersonSchema"] = JsonSerializer.Serialize(person.Where(kv => kv.Value != null).ToDictionary(kv => kv.Key, kv => kv.Value), JsonLd);

        ViewData["BreadcrumbSchema"] = _seo.GenerateBreadcrumbSchema(new List<BreadcrumbItem>
        {
            new() { Name = _l["team.public.home"], Url = baseUrl + "/" },
            new() { Name = _l["team.public.title"], Url = baseUrl + "/team" },
            new() { Name = name, Url = profileUrl }
        });

        return View(member);
    }
}
