using System.Globalization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Infrastructure.Data;
using BakkahHolding.Infrastructure.Services.Leads.Pipeline;
using BakkahHolding.Web.Helpers;
using BakkahHolding.Web.Security;
using BakkahHolding.Web.Services.Leads.Pipeline;
using BakkahHolding.Web.ViewModels.Leads;

namespace BakkahHolding.Web.Areas.Admin.Controllers;

/// <summary>
/// LM2: lead list, detail, edit, stage changes, notes, tags, documents, bulk actions and saved views.
/// EVERY lead read or write goes through the viewer's LeadScope (a lead outside the scope is a 404, exactly like a missing lead).
/// The class gate is leads.view.own; each mutating action adds its own permission (both must pass).
/// </summary>
[Area(AppConstants.Areas.Admin)]
[HasPermission(Permissions.Leads.ViewOwn, Permissions.Leads.ViewTeam, Permissions.Leads.ViewAll)]
public class LeadsController : Controller
{
    private const int ActivityPage = 30;

    private readonly ILeadService _leads;
    private readonly ILeadPipelineService _pipeline;
    private readonly ILeadLookupService _lookup;
    private readonly ILeadActivityService _activity;
    private readonly LeadDocumentService _documents;
    private readonly LeadFilterOptionsBuilder _options;
    private readonly IViewPermission _permission;
    private readonly IAuditLogService _audit;
    private readonly UserManager<ApplicationUser> _users;
    private readonly IProjectService _projects;
    private readonly IServiceCatalogService _services;

    public LeadsController(ILeadService leads, ILeadPipelineService pipeline, ILeadLookupService lookup, ILeadActivityService activity,
        LeadDocumentService documents, LeadFilterOptionsBuilder options, IViewPermission permission, IAuditLogService audit,
        UserManager<ApplicationUser> users, IProjectService projects, IServiceCatalogService services)
    {
        _leads = leads;
        _pipeline = pipeline;
        _lookup = lookup;
        _activity = activity;
        _documents = documents;
        _options = options;
        _permission = permission;
        _audit = audit;
        _users = users;
        _projects = projects;
        _services = services;
    }

    // ------------------------------------------------------------------------------------------------- list
    [HttpGet]
    public async Task<IActionResult> Index([FromQuery] LeadSearchQuery query, string? from, string? to, int? viewId, CancellationToken ct = default)
    {
        var scope = await this.GetLeadScopeAsync(ct);
        var userId = this.CurrentUserId();

        // A saved view supplies the filter unless the user is already paging/sorting inside it.
        if (viewId.HasValue)
        {
            var view = (await _pipeline.GetSavedViewsAsync(userId, ct)).FirstOrDefault(v => v.Id == viewId.Value);
            var saved = view == null ? null : LeadSavedViewJson.TryParse(view.FilterJson);
            if (saved != null)
            {
                saved.Page = Math.Max(1, query.Page);
                saved.SortBy = string.IsNullOrWhiteSpace(query.SortBy) ? saved.SortBy : query.SortBy;
                query = saved;
            }
        }

        query.Page = Math.Max(1, query.Page);
        query.PageSize = query.PageSize is 25 or 50 or 100 ? query.PageSize : 25;
        query.IncludeMerged = false;
        if (TryLocalDate(from, out var fromLocal)) query.CreatedFromUtc = DisplayTime.LocalDateToUtc(fromLocal);
        if (TryLocalDate(to, out var toLocal)) query.CreatedToUtc = DisplayTime.LocalDateToUtc(toLocal.AddDays(1));

        var options = await _options.BuildAsync(scope, ct);
        // A viewer who only sees their own leads cannot filter by other owners or teams.
        if (!options.CanSeeOthers)
        {
            query.OwnerUserId = null;
            query.TeamId = null;
        }

        var result = await _leads.SearchAsync(query, scope, ct);
        var vm = new LeadsIndexViewModel
        {
            Query = query,
            Result = result,
            Options = options,
            SavedViews = await _pipeline.GetSavedViewsAsync(userId, ct),
            ActiveViewId = viewId,
            ScopeLevel = scope.Level,
            FilterJson = LeadSavedViewJson.Serialize(query),
            CreatedFromText = query.CreatedFromUtc.HasValue ? DisplayTime.ToLocal(query.CreatedFromUtc.Value).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : string.Empty,
            CreatedToText = query.CreatedToUtc.HasValue ? DisplayTime.ToLocal(query.CreatedToUtc.Value.AddDays(-1)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : string.Empty,
            MaxBulk = LeadPipelineService.MaxBulk
        };
        return View(vm);
    }

    // ------------------------------------------------------------------------------------------------- detail
    [HttpGet]
    public async Task<IActionResult> Details(int id, string? af, long? before, CancellationToken ct = default)
    {
        var scope = await this.GetLeadScopeAsync(ct);
        var lead = await _leads.GetAsync(id, scope, ct);
        if (lead == null) return NotFound();

        var filter = new LeadActivityFilter();
        var activityFilter = af is "notes" or "comms" or "human" ? af : "all";
        switch (activityFilter)
        {
            case "notes": filter.Types = new[] { LeadActivityType.Note }; break;
            case "comms": filter.Types = LeadPipelineUi.CommTypes; break;
            case "human": filter.HideSystem = true; break;
        }
        var page = (await _activity.ListAsync(id, scope, filter, ActivityPage + 1, before, ct)).ToList();
        long? older = null;
        if (page.Count > ActivityPage)
        {
            page = page.Take(ActivityPage).ToList();
            older = page[^1].Id;
        }

        var notes = await _activity.ListAsync(id, scope, new LeadActivityFilter { Types = new[] { LeadActivityType.Note } }, 100, null, ct);
        var stagesAll = await _lookup.GetStagesAsync(true, ct);
        var reasonsAll = await _lookup.GetLostReasonsAsync(true, ct);
        Lead? mergedInto = null;
        if (lead.MergedIntoLeadId.HasValue) mergedInto = await _leads.GetAsync(lead.MergedIntoLeadId.Value, scope, ct);

        var vm = new LeadDetailsViewModel
        {
            Lead = lead,
            OwnerName = await UserNameAsync(lead.OwnerUserId),
            CreatedByName = await UserNameAsync(lead.CreatedByUserId),
            LinkedUserName = await UserNameAsync(lead.UserId),
            MergedInto = mergedInto,
            Activities = page,
            Notes = notes,
            Documents = await _documents.ListAsync(id, scope, ct),
            Stages = stagesAll.Where(s => s.IsActive).ToList(),
            StageById = stagesAll.ToDictionary(s => s.Id),
            LostReasons = reasonsAll.Where(r => r.IsActive).ToList(),
            LostReasonById = reasonsAll.ToDictionary(r => r.Id),
            AllTags = await _lookup.GetTagsAsync(false, ct),
            TagIds = lead.TagMaps.Select(m => m.TagId).ToHashSet(),
            ActivityFilter = activityFilter,
            OlderBeforeId = older
        };
        return View(vm);
    }

    // ------------------------------------------------------------------------------------------------- edit
    [HttpGet]
    [HasPermission(Permissions.Leads.Edit)]
    public async Task<IActionResult> Edit(int id, CancellationToken ct = default)
    {
        var scope = await this.GetLeadScopeAsync(ct);
        var lead = await _leads.GetAsync(id, scope, ct);
        if (lead == null) return NotFound();
        var vm = new LeadEditViewModel
        {
            Id = lead.Id,
            ReferenceNo = lead.ReferenceNo,
            Name = lead.Name,
            Phone = lead.Phone,
            Email = lead.Email,
            AlternatePhone = lead.AlternatePhone,
            PreferredLanguage = lead.PreferredLanguage,
            SourceId = lead.SourceId,
            SourceDetail = lead.SourceDetail,
            InterestType = lead.InterestType,
            PropertyId = lead.PropertyId,
            ProjectId = lead.ProjectId,
            ServiceItemId = lead.ServiceItemId,
            BudgetMin = lead.BudgetMin,
            BudgetMax = lead.BudgetMax,
            PreferredArea = lead.PreferredArea,
            Timeline = lead.Timeline,
            ExpectedValue = lead.ExpectedValue,
            RowVersion = lead.RowVersion == null ? null : Convert.ToBase64String(lead.RowVersion),
            PropertyLabel = lead.Property?.Title
        };
        await FillEditListsAsync(vm, ct);
        return View(vm);
    }

    [HttpPost, ValidateAntiForgeryToken]
    [HasPermission(Permissions.Leads.Edit)]
    public async Task<IActionResult> Edit(int id, LeadEditViewModel model, CancellationToken ct = default)
    {
        var scope = await this.GetLeadScopeAsync(ct);
        model.Id = id;
        if (!ModelState.IsValid || string.IsNullOrWhiteSpace(model.Name))
        {
            if (string.IsNullOrWhiteSpace(model.Name)) ModelState.AddModelError(nameof(model.Name), Flash("leads.pipeline.err.nameRequired"));
            return await RedisplayEditAsync(model, scope, ct);
        }
        if (model.BudgetMin < 0 || model.BudgetMax < 0 || model.ExpectedValue < 0
            || (model.BudgetMin.HasValue && model.BudgetMax.HasValue && model.BudgetMax < model.BudgetMin))
        {
            ModelState.AddModelError(nameof(model.BudgetMin), Flash("leads.pipeline.err.budgetInvalid"));
            return await RedisplayEditAsync(model, scope, ct);
        }

        byte[]? rowVersion = null;
        if (!string.IsNullOrEmpty(model.RowVersion))
        {
            try { rowVersion = Convert.FromBase64String(model.RowVersion); }
            catch (FormatException) { rowVersion = null; }
        }
        var language = model.PreferredLanguage == "bn" ? "bn" : "en";
        var update = new LeadUpdate
        {
            Name = model.Name.Trim(),
            Phone = Clean(model.Phone),
            Email = Clean(model.Email),
            AlternatePhone = Clean(model.AlternatePhone),
            PreferredLanguage = language,
            SourceId = model.SourceId,
            SourceDetail = Clean(model.SourceDetail),
            InterestType = Enum.IsDefined(model.InterestType) ? model.InterestType : LeadInterestType.Unknown,
            PropertyId = model.PropertyId > 0 ? model.PropertyId : null,
            ProjectId = model.ProjectId > 0 ? model.ProjectId : null,
            ServiceItemId = model.ServiceItemId > 0 ? model.ServiceItemId : null,
            BudgetMin = model.BudgetMin,
            BudgetMax = model.BudgetMax,
            PreferredArea = Clean(model.PreferredArea),
            Timeline = Enum.IsDefined(model.Timeline) ? model.Timeline : LeadTimeline.Unknown,
            ExpectedValue = model.ExpectedValue,
            RowVersion = rowVersion
        };

        var result = await _leads.UpdateAsync(id, update, scope, this.CurrentUserId(), ct);
        if (result.Success)
        {
            TempData["Success"] = "leads.pipeline.flash.updated";
            return RedirectToAction(nameof(Details), new { id });
        }
        if (result.ErrorKey == "leads.err.notFound") return NotFound();
        // The clashing lead is only linked when the editor may see it; otherwise the message stays generic (no id, no link).
        model.ConflictLeadId = result.ConflictLeadId.HasValue
            && await _leads.GetAsync(result.ConflictLeadId.Value, scope, ct) != null ? result.ConflictLeadId : null;
        ModelState.AddModelError(string.Empty, Flash(result.ErrorKey ?? "leads.err.saveConflict"));
        return await RedisplayEditAsync(model, scope, ct);
    }

    // ------------------------------------------------------------------------------------------------- stage / reopen / tags / temperature / note
    [HttpPost, ValidateAntiForgeryToken]
    [HasPermission(Permissions.Leads.Edit)]
    public async Task<IActionResult> ChangeStage(int leadId, int stageId, int? lostReasonId, string? note, string? returnUrl, CancellationToken ct = default)
    {
        var scope = await this.GetLeadScopeAsync(ct);
        var result = await _pipeline.MoveToStageAsync(leadId, stageId, lostReasonId, note, scope, this.CurrentUserId(), ct);
        return Back(result, "leads.pipeline.flash.stageChanged", leadId, returnUrl, "timeline");
    }

    [HttpPost, ValidateAntiForgeryToken]
    [HasPermission(Permissions.Leads.Edit)]
    public async Task<IActionResult> Reopen(int leadId, int? stageId, string? returnUrl, CancellationToken ct = default)
    {
        var scope = await this.GetLeadScopeAsync(ct);
        var result = await _pipeline.ReopenAsync(leadId, stageId, scope, this.CurrentUserId(), ct);
        return Back(result, "leads.pipeline.flash.reopened", leadId, returnUrl, "timeline");
    }

    [HttpPost, ValidateAntiForgeryToken]
    [HasPermission(Permissions.Leads.Edit)]
    public async Task<IActionResult> SetTags(int leadId, List<int>? tagIds, string? returnUrl, CancellationToken ct = default)
    {
        var scope = await this.GetLeadScopeAsync(ct);
        var result = await _pipeline.SetTagsAsync(leadId, tagIds ?? new List<int>(), scope, this.CurrentUserId(), ct);
        return Back(result, "leads.pipeline.flash.tagsSaved", leadId, returnUrl, "tags");
    }

    [HttpPost, ValidateAntiForgeryToken]
    [HasPermission(Permissions.Leads.Edit)]
    public async Task<IActionResult> SetTemperature(int leadId, LeadTemperature temperature, string? returnUrl, CancellationToken ct = default)
    {
        var scope = await this.GetLeadScopeAsync(ct);
        var result = await _pipeline.SetTemperatureAsync(leadId, temperature, scope, this.CurrentUserId(), ct);
        return Back(result, "leads.pipeline.flash.temperatureSaved", leadId, returnUrl, "timeline");
    }

    [HttpPost, ValidateAntiForgeryToken]
    [HasPermission(Permissions.Leads.Edit)]
    public async Task<IActionResult> Note(int leadId, string? body, string? returnUrl, CancellationToken ct = default)
    {
        var text = (body ?? string.Empty).Trim();
        if (text.Length == 0) return Back(LeadResult.Fail("leads.pipeline.err.noteRequired"), "", leadId, returnUrl, "notes");
        if (text.Length > 4000) text = text[..4000];
        var scope = await this.GetLeadScopeAsync(ct);
        var result = await _activity.LogAsync(new LeadActivityRequest
        {
            LeadId = leadId,
            Type = LeadActivityType.Note,
            Body = text,
            ActorUserId = this.CurrentUserId()
        }, scope, ct);
        return Back(result, "leads.pipeline.flash.noteAdded", leadId, returnUrl, "notes");
    }

    // ------------------------------------------------------------------------------------------------- bulk
    [HttpPost, ValidateAntiForgeryToken]
    [HasPermission(Permissions.Leads.Edit)]
    public async Task<IActionResult> Bulk(LeadBulkForm form, CancellationToken ct = default)
    {
        var fallback = Url.Action(nameof(Index), "Leads", new { area = AppConstants.Areas.Admin }) ?? "/Admin/Leads";
        var back = this.SafeReturnUrl(form.ReturnUrl, fallback);
        if (!Enum.TryParse<LeadBulkAction>(form.BulkAction, true, out var action) || !Enum.IsDefined(action))
        {
            TempData["Error"] = "leads.pipeline.err.bulkAction";
            return LocalRedirect(back);
        }
        // Each action needs its own permission on top of leads.edit.
        var allowed = action switch
        {
            LeadBulkAction.Assign => _permission.Can(Permissions.Leads.Assign),
            LeadBulkAction.Delete => _permission.Can(Permissions.Leads.Delete),
            _ => true
        };
        if (!allowed) return Forbid();

        var scope = await this.GetLeadScopeAsync(ct);
        IReadOnlyList<int> ids = form.LeadIds.Where(i => i > 0).Distinct().ToList();
        if (form.AllMatching)
        {
            var q = LeadSavedViewJson.TryParse(form.FilterJson) ?? new LeadSearchQuery();
            ids = await _leads.SearchIdsAsync(q, scope, LeadPipelineService.MaxBulk, ct);
        }
        if (ids.Count == 0)
        {
            TempData["Error"] = "leads.pipeline.err.bulkNone";
            return LocalRedirect(back);
        }

        var request = new LeadBulkRequest(ids, action, form.UserId, form.StageId, form.LostReasonId, form.TagId, form.Temperature);
        var result = await _pipeline.BulkAsync(request, scope, this.CurrentUserId(), ct);
        if (result.Succeeded > 0)
            TempData["Success"] = "leads.pipeline.flash.bulkDone|" + result.Succeeded + "|" + result.Skipped;
        else
            TempData["Error"] = result.ErrorKeys.Count > 0 ? result.ErrorKeys[0] : "leads.pipeline.err.bulkNone";
        return LocalRedirect(back);
    }

    // ------------------------------------------------------------------------------------------------- delete / anonymize
    [HttpPost, ValidateAntiForgeryToken]
    [HasPermission(Permissions.Leads.Delete)]
    public async Task<IActionResult> Delete(int id, CancellationToken ct = default)
    {
        var scope = await this.GetLeadScopeAsync(ct);
        var result = await _leads.DeleteAsync(id, scope, this.CurrentUserId(), ct);
        if (!result.Success)
        {
            TempData["Error"] = result.ErrorKey ?? "leads.err.notFound";
            return RedirectToAction(nameof(Details), new { id });
        }
        TempData["Success"] = "leads.pipeline.flash.deleted";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken]
    [HasPermission(Permissions.Leads.Privacy)]
    public async Task<IActionResult> Anonymize(int id, CancellationToken ct = default)
    {
        var scope = await this.GetLeadScopeAsync(ct);
        var result = await _leads.AnonymizeAsync(id, scope, this.CurrentUserId(), ct);
        return Back(result, "leads.pipeline.flash.anonymized", id, null, "timeline");
    }

    // ------------------------------------------------------------------------------------------------- documents
    [HttpPost, ValidateAntiForgeryToken]
    [HasPermission(Permissions.Leads.Edit)]
    [RequestSizeLimit(LeadDocumentStorage.MaxBytes + 1024 * 1024)]
    public async Task<IActionResult> UploadDocument(int leadId, string? title, IFormFile? file, string? returnUrl, CancellationToken ct = default)
    {
        if (file == null || file.Length == 0) return Back(LeadResult.Fail("leads.pipeline.err.fileRequired"), "", leadId, returnUrl, "documents");
        var scope = await this.GetLeadScopeAsync(ct);
        await using var stream = file.OpenReadStream();
        var result = await _documents.UploadAsync(leadId, title, stream, file.FileName, file.Length, scope, this.CurrentUserId(), ct);
        return Back(result, "leads.pipeline.flash.documentAdded", leadId, returnUrl, "documents");
    }

    /// <summary>Streams a document after the scope check; always a download, never rendered inline, never cached.</summary>
    [HttpGet]
    public async Task<IActionResult> Document(int id, CancellationToken ct = default)
    {
        var scope = await this.GetLeadScopeAsync(ct);
        var opened = await _documents.OpenAsync(id, scope, ct);
        if (opened == null) return NotFound();
        Response.Headers.CacheControl = "private, no-store";
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return File(opened.Value.File.Stream, opened.Value.File.ContentType, opened.Value.Document.FileName);
    }

    [HttpPost, ValidateAntiForgeryToken]
    [HasPermission(Permissions.Leads.Edit)]
    public async Task<IActionResult> DeleteDocument(int id, string? returnUrl, CancellationToken ct = default)
    {
        var scope = await this.GetLeadScopeAsync(ct);
        var result = await _documents.DeleteAsync(id, scope, this.CurrentUserId(), ct);
        if (!result.Success) return NotFound();
        return Back(result, "leads.pipeline.flash.documentRemoved", result.LeadId ?? 0, returnUrl, "documents");
    }

    // ------------------------------------------------------------------------------------------------- saved views
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveView(string? name, string? filterJson, bool isShared, CancellationToken ct = default)
    {
        var view = new LeadSavedView
        {
            Name = name ?? string.Empty,
            FilterJson = filterJson ?? "{}",
            // Sharing a view with every lead user is a configuration act: leads.settings only.
            IsShared = isShared && _permission.Can(Permissions.Leads.Settings)
        };
        var result = await _pipeline.SaveViewAsync(view, this.CurrentUserId(), ct);
        if (!result.Success)
        {
            TempData["Error"] = result.ErrorKey ?? "leads.pipeline.err.invalidFilter";
            return RedirectToAction(nameof(Index));
        }
        TempData["Success"] = "leads.pipeline.flash.viewSaved";
        return RedirectToAction(nameof(Index), new { viewId = result.LeadId });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteView(int id, CancellationToken ct = default)
    {
        var result = await _pipeline.DeleteViewAsync(id, this.CurrentUserId(), ct);
        if (result.Success) TempData["Success"] = "leads.pipeline.flash.viewDeleted";
        else TempData["Error"] = result.ErrorKey ?? "leads.pipeline.err.viewNotFound";
        return RedirectToAction(nameof(Index));
    }

    // ------------------------------------------------------------------------------------------------- helpers
    private IActionResult Back(LeadResult result, string successKey, int leadId, string? returnUrl, string tab)
    {
        var fallback = (Url.Action(nameof(Details), "Leads", new { area = AppConstants.Areas.Admin, id = leadId }) ?? "/Admin/Leads") + "#" + tab;
        var target = this.SafeReturnUrl(returnUrl, fallback);
        if (result.Success) { if (successKey.Length > 0) TempData["Success"] = successKey; }
        else TempData["Error"] = result.ErrorKey ?? "leads.err.notFound";
        return LocalRedirect(target);
    }

    private async Task<string?> UserNameAsync(string? userId)
    {
        if (string.IsNullOrEmpty(userId)) return null;
        var user = await _users.FindByIdAsync(userId);
        if (user == null) return null;
        var name = (user.FirstName + " " + user.LastName).Trim();
        return name.Length > 0 ? name : user.Email;
    }

    private async Task FillEditListsAsync(LeadEditViewModel vm, CancellationToken ct)
    {
        vm.Sources = await _lookup.GetSourcesAsync(true, ct);
        vm.Projects = (await _projects.GetAllProjectsAsync()).Select(p => new LeadLookupOption(p.Id, p.Title, p.TitleBn)).ToList();
        var items = await _services.SearchItemsAsync(null, null, 1, 200, ct);
        vm.Services = items.Items.Select(s => new LeadLookupOption(s.Id, s.NameEn, s.NameBn)).ToList();
    }

    private async Task<IActionResult> RedisplayEditAsync(LeadEditViewModel model, LeadScope scope, CancellationToken ct)
    {
        var lead = await _leads.GetAsync(model.Id, scope, ct);
        if (lead == null) return NotFound();
        model.ReferenceNo = lead.ReferenceNo;
        model.PropertyLabel = lead.Property?.Title;
        await FillEditListsAsync(model, ct);
        return View(model);
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static bool TryLocalDate(string? text, out DateTime date) =>
        DateTime.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);

    private string Flash(string key) => HttpContext.RequestServices.GetRequiredService<ILocalizer>()[key];
}
