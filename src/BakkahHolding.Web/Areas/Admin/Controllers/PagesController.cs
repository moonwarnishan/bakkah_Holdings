using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Web.Security;
using BakkahHolding.Web.Services.SettingsCms;

namespace BakkahHolding.Web.Areas.Admin.Controllers;

/// <summary>Content pages (terms, privacy, about, ...) with English and Bangla variants of every text field.</summary>
[Area(AppConstants.Areas.Admin)]
public class PagesController : Controller
{
    private readonly IPageService _pageService;
    private readonly IAuditLogService _audit;
    private readonly ILocalizer _l;
    private readonly Ganss.Xss.HtmlSanitizer _sanitizer;

    public PagesController(IPageService pageService, IAuditLogService audit, ILocalizer localizer, Ganss.Xss.HtmlSanitizer sanitizer)
    {
        _pageService = pageService;
        _audit = audit;
        _l = localizer;
        _sanitizer = sanitizer;
    }

    [HasPermission(Permissions.Pages.View)]
    public async Task<IActionResult> Index()
    {
        var pages = await _pageService.GetAllPagesForAdminAsync();
        return View(pages.ToList());
    }

    [HasPermission(Permissions.Pages.Create)]
    public IActionResult Create() => View(new PageFormModel());

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.Pages.Create)]
    public async Task<IActionResult> Create(PageFormModel form)
    {
        Validate(form);
        if (!ModelState.IsValid) return View(form);

        var page = new Page { UserId = User.FindFirstValue(ClaimTypes.NameIdentifier) };
        Apply(form, page);
        var created = await _pageService.CreatePageAsync(page);

        await _audit.LogAsync(AuditActions.Created, nameof(Page), created.Id.ToString(), $"Page '{created.Title}' created");
        TempData["Success"] = _l["settings.saved"];
        return RedirectToAction(nameof(Index));
    }

    [HasPermission(Permissions.Pages.Edit)]
    public async Task<IActionResult> Edit(int id)
    {
        var page = await _pageService.GetPageByIdAsync(id);
        if (page == null) return NotFound();

        return View(new PageFormModel
        {
            Id = page.Id,
            Slug = page.Slug,
            Title = page.Title,
            TitleBn = page.TitleBn,
            Content = page.Content,
            ContentBn = page.ContentBn,
            Description = page.Description,
            DescriptionBn = page.DescriptionBn,
            MetaTitle = page.MetaTitle,
            MetaTitleBn = page.MetaTitleBn,
            MetaDescription = page.MetaDescription,
            MetaDescriptionBn = page.MetaDescriptionBn,
            Template = page.Template,
            IsActive = page.IsActive
        });
    }

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.Pages.Edit)]
    public async Task<IActionResult> Edit(int id, PageFormModel form)
    {
        form.Id = id;
        Validate(form);
        if (!ModelState.IsValid)
        {
            var existing = await _pageService.GetPageByIdAsync(id);
            if (existing == null) return NotFound();
            form.Slug = existing.Slug;
            return View(form);
        }

        var page = new Page();
        Apply(form, page);
        if (!await _pageService.UpdatePageAsync(id, page)) return NotFound();

        await _audit.LogAsync(AuditActions.Updated, nameof(Page), id.ToString(), $"Page '{page.Title}' updated");
        TempData["Success"] = _l["settings.saved"];
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.Pages.Delete)]
    public async Task<IActionResult> Delete(int id)
    {
        var page = await _pageService.GetPageByIdAsync(id);
        if (page == null) return NotFound();

        var title = page.Title;
        if (!await _pageService.DeletePageAsync(id, User.Identity?.Name)) return NotFound();

        await _audit.LogAsync(AuditActions.Deleted, nameof(Page), id.ToString(), $"Page '{title}' deleted");
        TempData["Success"] = _l["settings.pages.deleted"];
        return RedirectToAction(nameof(Index));
    }

    // ---------------------------------------------------------------------------------------------

    private void Validate(PageFormModel f)
    {
        if (string.IsNullOrWhiteSpace(f.Title)) ModelState.AddModelError(nameof(PageFormModel.Title), _l["settings.err.required"]);
        void Len(string name, string? value, int max)
        {
            if (value != null && value.Length > max)
                ModelState.AddModelError(name, _l.Get("settings.err.maxLength", max));
        }
        Len(nameof(PageFormModel.Title), f.Title, 200);
        Len(nameof(PageFormModel.TitleBn), f.TitleBn, 200);
        Len(nameof(PageFormModel.MetaTitle), f.MetaTitle, 200);
        Len(nameof(PageFormModel.MetaTitleBn), f.MetaTitleBn, 200);
        Len(nameof(PageFormModel.MetaDescription), f.MetaDescription, 500);
        Len(nameof(PageFormModel.MetaDescriptionBn), f.MetaDescriptionBn, 500);
        Len(nameof(PageFormModel.Description), f.Description, 1000);
        Len(nameof(PageFormModel.DescriptionBn), f.DescriptionBn, 1000);
        if (!Enum.IsDefined(f.Template)) ModelState.AddModelError(nameof(PageFormModel.Template), _l["settings.err.invalidChoice"]);
    }

    /// <summary>Copies the form into the entity. Rich content is sanitised on the way in (and again when rendered).</summary>
    private void Apply(PageFormModel f, Page page)
    {
        string? Plain(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        string? Html(string? s) => string.IsNullOrWhiteSpace(s) ? null : _sanitizer.Sanitize(s);

        page.Title = f.Title!.Trim();
        page.TitleBn = Plain(f.TitleBn);
        page.Content = Html(f.Content);
        page.ContentBn = Html(f.ContentBn);
        page.Description = Plain(f.Description);
        page.DescriptionBn = Plain(f.DescriptionBn);
        page.MetaTitle = Plain(f.MetaTitle);
        page.MetaTitleBn = Plain(f.MetaTitleBn);
        page.MetaDescription = Plain(f.MetaDescription);
        page.MetaDescriptionBn = Plain(f.MetaDescriptionBn);
        page.Template = f.Template;
        page.IsActive = f.IsActive;
    }
}
