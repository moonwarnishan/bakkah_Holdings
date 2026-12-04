using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Application.Services.Leads;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Infrastructure.Data;
using BakkahHolding.Web.Helpers;
using BakkahHolding.Web.Security;
using BakkahHolding.Web.ViewModels.Leads;

namespace BakkahHolding.Web.Areas.Admin.Controllers;

/// <summary>
/// LM1: quick add of a lead that came by phone, walk-in, manual entry or referral. It goes through ILeadService.CreateOrMergeAsync,
/// so a person who is already an open lead is merged automatically; the result page says which happened.
/// </summary>
[Area(AppConstants.Areas.Admin)]
[HasPermission(Permissions.Leads.Create)]
public class LeadQuickAddController : Controller
{
    /// <summary>Source kinds a person may pick by hand. Website, newsletter and CSV import sources are written by the system.</summary>
    private static readonly LeadSourceKind[] ManualKinds =
        { LeadSourceKind.Phone, LeadSourceKind.WalkIn, LeadSourceKind.Manual, LeadSourceKind.Referral, LeadSourceKind.Email, LeadSourceKind.Other };

    private readonly ILeadService _leads;
    private readonly ILeadLookupService _lookups;
    private readonly ILeadSettingsService _settings;
    private readonly ApplicationDbContext _db;
    private readonly ILocalizer _l;

    public LeadQuickAddController(ILeadService leads, ILeadLookupService lookups, ILeadSettingsService settings, ApplicationDbContext db, ILocalizer l)
    {
        _leads = leads;
        _lookups = lookups;
        _settings = settings;
        _db = db;
        _l = l;
    }

    [HttpGet]
    public async Task<IActionResult> Index(string? name = null, string? phone = null, string? email = null, string? message = null)
    {
        var page = await BuildPageAsync(new LeadQuickAddModel
        {
            Name = Trim(name, 200) ?? string.Empty,
            Phone = Trim(phone, 40),
            Email = Trim(email, 256),
            Message = Trim(message, 4000),
            PreferredLanguage = _l.Language
        });
        return View(page);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(LeadQuickAddModel form)
    {
        var sources = await AllowedSourcesAsync();
        var source = sources.FirstOrDefault(s => string.Equals(s.Code, form.SourceCode, StringComparison.OrdinalIgnoreCase));
        if (source == null) ModelState.AddModelError(nameof(form.SourceCode), "leads.capture.err.sourceRequired");

        if (string.IsNullOrWhiteSpace(form.Phone) && string.IsNullOrWhiteSpace(form.Email))
            ModelState.AddModelError(string.Empty, "leads.err.noContact");
        else
        {
            if (!string.IsNullOrWhiteSpace(form.Phone) && LeadNormalizer.NormalizePhone(form.Phone) == null)
                ModelState.AddModelError(nameof(form.Phone), "public.contact.err.phoneInvalid");
            if (!string.IsNullOrWhiteSpace(form.Email) && LeadNormalizer.NormalizeEmail(form.Email) == null)
                ModelState.AddModelError(nameof(form.Email), "public.contact.err.emailInvalid");
        }

        if (!ModelState.IsValid) return View("Index", await BuildPageAsync(form));

        var s = await _settings.GetAsync(HttpContext.RequestAborted);
        var consentText = _l.IsBangla && !string.IsNullOrWhiteSpace(s.ConsentTextBn) ? s.ConsentTextBn : s.ConsentTextEn;
        var language = form.PreferredLanguage?.StartsWith("bn", StringComparison.OrdinalIgnoreCase) == true ? "bn" : "en";

        var result = await _leads.CreateOrMergeAsync(new LeadSubmission
        {
            Name = form.Name,
            Phone = form.Phone,
            Email = form.Email,
            Message = form.Message,
            SourceCode = source!.Code,
            FormKey = "quick-add",
            InterestType = form.InterestType,
            PropertyId = form.PropertyId,
            ProjectId = form.ProjectId,
            ServiceItemId = form.ServiceItemId,
            BudgetMin = form.BudgetMin,
            BudgetMax = form.BudgetMax,
            PreferredArea = form.PreferredArea,
            Timeline = form.Timeline,
            PreferredLanguage = language,
            ReferredBy = form.ReferredBy,
            ActorUserId = this.CurrentUserId(),
            ConsentGiven = form.ConsentGiven,
            ConsentText = form.ConsentGiven ? consentText : null,
            ConsentTextVersion = s.ConsentVersion
        }, HttpContext.RequestAborted);

        if (result.Outcome == LeadSubmitOutcome.Rejected)
        {
            ModelState.AddModelError(string.Empty, result.ErrorKey ?? "leads.err.saveConflict");
            return View("Index", await BuildPageAsync(form));
        }

        // The existing lead may belong to someone else: only a lead inside the scope is shown with its reference and link.
        var visible = false;
        if (result.LeadId.HasValue)
        {
            var scope = await this.GetLeadScopeAsync(HttpContext.RequestAborted);
            visible = await _leads.GetAsync(result.LeadId.Value, scope, HttpContext.RequestAborted) != null;
        }

        return View("Result", new LeadQuickAddResultModel
        {
            Outcome = result.Outcome,
            LeadId = result.LeadId,
            ReferenceNo = visible ? result.ReferenceNo : null,
            Visible = visible
        });
    }

    private async Task<IReadOnlyList<LeadSource>> AllowedSourcesAsync()
    {
        var all = await _lookups.GetSourcesAsync(false, HttpContext.RequestAborted);
        return all.Where(s => s.IsActive && ManualKinds.Contains(s.Kind)).OrderBy(s => s.SortOrder).ToList();
    }

    private async Task<LeadQuickAddPage> BuildPageAsync(LeadQuickAddModel form)
    {
        var ct = HttpContext.RequestAborted;
        var sources = (await AllowedSourcesAsync()).Select(s => (s.Code, s.Name(_l.Language))).ToList();
        if (string.IsNullOrEmpty(form.SourceCode) && sources.Count > 0) form.SourceCode = sources[0].Code;

        var properties = await _db.Properties.AsNoTracking().Where(p => p.IsActive).OrderByDescending(p => p.CreatedAt).Take(300)
            .Select(p => new { p.Id, p.Title, p.TitleBn }).ToListAsync(ct);
        var projects = await _db.Projects.AsNoTracking().Where(p => p.IsActive).OrderByDescending(p => p.CreatedAt).Take(200)
            .Select(p => new { p.Id, p.Title, p.TitleBn }).ToListAsync(ct);
        var services = await _db.ServiceItems.AsNoTracking().Where(p => p.IsActive).OrderBy(p => p.NameEn).Take(300)
            .Select(p => new { p.Id, p.NameEn, p.NameBn }).ToListAsync(ct);

        return new LeadQuickAddPage
        {
            Form = form,
            Sources = sources,
            Properties = properties.Select(p => new LeadPickItem(p.Id, Pick(p.Title, p.TitleBn))).ToList(),
            Projects = projects.Select(p => new LeadPickItem(p.Id, Pick(p.Title, p.TitleBn))).ToList(),
            Services = services.Select(p => new LeadPickItem(p.Id, Pick(p.NameEn, p.NameBn))).ToList()
        };
    }

    private string Pick(string en, string? bn) => _l.IsBangla && !string.IsNullOrWhiteSpace(bn) ? bn : en;

    private static string? Trim(string? value, int max)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var v = value.Trim();
        return v.Length <= max ? v : v[..max];
    }
}
