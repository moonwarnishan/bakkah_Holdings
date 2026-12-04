using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Web.Security;

namespace BakkahHolding.Web.Areas.Admin.Controllers;

[Area(AppConstants.Areas.Admin)]
[HasPermission(Permissions.Marketing.EmailTemplates)]
public class EmailTemplatesController : Controller
{
    private readonly IEmailTemplateService _emailTemplateService;

    public EmailTemplatesController(IEmailTemplateService emailTemplateService)
    {
        _emailTemplateService = emailTemplateService;
    }

    public async Task<IActionResult> Index()
    {
        var templates = await _emailTemplateService.GetAllOrderedByNameAsync();
        return View(templates);
    }

    public IActionResult Create()
    {
        return View(new EmailTemplate());
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(EmailTemplate model)
    {
        if (ModelState.IsValid)
        {
            await _emailTemplateService.CreateAsync(model, User.Identity?.Name);
            TempData["Success"] = "flash.email.template.created.successfully";
            return RedirectToAction(nameof(Index));
        }
        return View(model);
    }

    public async Task<IActionResult> Edit(int id)
    {
        var template = await _emailTemplateService.GetByIdAsync(id);
        if (template == null)
            return NotFound();
        return View(template);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, EmailTemplate model)
    {
        if (id != model.Id)
            return NotFound();

        if (ModelState.IsValid)
        {
            var updated = await _emailTemplateService.UpdateAsync(id, model, User.Identity?.Name);
            if (!updated)
                return NotFound();

            TempData["Success"] = "flash.email.template.updated.successfully";
            return RedirectToAction(nameof(Index));
        }
        return View(model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id)
    {
        var deleted = await _emailTemplateService.DeleteAsync(id, User.Identity?.Name);
        if (deleted)
        {
            TempData["Success"] = "flash.email.template.deleted.successfully";
        }
        return RedirectToAction(nameof(Index));
    }

    public async Task<IActionResult> Preview(int id)
    {
        var template = await _emailTemplateService.GetByIdAsync(id);
        if (template == null)
            return NotFound();
        return View(template);
    }
}
