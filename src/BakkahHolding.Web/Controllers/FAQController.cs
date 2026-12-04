using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;

namespace BakkahHolding.Web.Controllers;

// Public by design: anonymous visitors use this part of the site (no data of other users is exposed).
[Microsoft.AspNetCore.Authorization.AllowAnonymous]
public class FAQController : Controller
{
    private ILocalizer Loc => HttpContext.RequestServices.GetRequiredService<ILocalizer>();

    private readonly IFAQService _faqService;
    private readonly ISeoService _seoService;

    public FAQController(IFAQService faqService, ISeoService seoService)
    {
        _faqService = faqService;
        _seoService = seoService;
    }

    public async Task<IActionResult> Index(int? categoryId = null)
    {
        var faqs = categoryId.HasValue
            ? await _faqService.GetFAQsByCategoryAsync(categoryId.Value)
            : await _faqService.GetActiveFAQsAsync();

        ViewBag.Categories = await _faqService.GetActiveCategoriesAsync();
        ViewBag.SelectedCategoryId = categoryId;

        // SEO
        ViewData["Seo"] = _seoService.GetPageSeo(
            Loc["public.faq.title"],
            Loc["public.seo.faqDesc"]
        );

        // FAQ Schema for rich snippets
        var faqSchemaItems = faqs.Select(f => new FAQSchemaItem
        {
            Question = f.Question,
            Answer = f.Answer
        }).ToList();
        ViewData["FAQSchema"] = _seoService.GenerateFAQSchema(faqSchemaItems);

        // Breadcrumb
        var breadcrumbs = new List<BreadcrumbItem>
        {
            new() { Name = Loc["public.nav.home"], Url = "/" },
            new() { Name = Loc["public.nav.faq"], Url = "/FAQ" }
        };
        ViewData["BreadcrumbSchema"] = _seoService.GenerateBreadcrumbSchema(breadcrumbs);

        return View(faqs);
    }
}
