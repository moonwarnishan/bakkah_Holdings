using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;

namespace BakkahHolding.Web.Controllers;

// Public by design: anonymous visitors use this part of the site (no data of other users is exposed).
[Microsoft.AspNetCore.Authorization.AllowAnonymous]
public class PageController : Controller
{
    private readonly IPageService _pageService;

    public PageController(IPageService pageService)
    {
        _pageService = pageService;
    }

    public async Task<IActionResult> Show(string slug)
    {
        var page = await _pageService.GetPageBySlugAsync(slug);
        if (page == null)
            return NotFound();

        return View(page);
    }

    public async Task<IActionResult> About()
    {
        var page = await _pageService.GetPageBySlugAsync("about");
        return View(page);
    }
}
