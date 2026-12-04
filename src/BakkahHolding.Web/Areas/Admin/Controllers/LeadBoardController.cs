using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Infrastructure.Services.Leads.Pipeline;
using BakkahHolding.Web.Helpers;
using BakkahHolding.Web.Security;
using BakkahHolding.Web.Services.Leads.Pipeline;
using BakkahHolding.Web.ViewModels.Leads;

namespace BakkahHolding.Web.Areas.Admin.Controllers;

/// <summary>
/// LM2: Kanban board. Same visibility scope as the list: cards the viewer may not see are never queried.
/// Drag and drop is external js (lead-board.js) calling Move / Column with the antiforgery header.
/// </summary>
[Area(AppConstants.Areas.Admin)]
[HasPermission(Permissions.Leads.ViewOwn, Permissions.Leads.ViewTeam, Permissions.Leads.ViewAll)]
public class LeadBoardController : Controller
{
    private readonly LeadPipelineService _pipeline;
    private readonly ILeadSettingsService _settings;
    private readonly LeadFilterOptionsBuilder _options;
    private readonly LeadPartialRenderer _renderer;
    private readonly ILocalizer _l;
    private readonly ILeadLookupService _lookup;
    private readonly IViewPermission _permission;

    public LeadBoardController(LeadPipelineService pipeline, ILeadSettingsService settings, LeadFilterOptionsBuilder options,
        LeadPartialRenderer renderer, ILocalizer l, ILeadLookupService lookup, IViewPermission permission)
    {
        _pipeline = pipeline;
        _settings = settings;
        _options = options;
        _renderer = renderer;
        _l = l;
        _lookup = lookup;
        _permission = permission;
    }

    [HttpGet]
    public async Task<IActionResult> Index([FromQuery] LeadSearchQuery query, CancellationToken ct = default)
    {
        var scope = await this.GetLeadScopeAsync(ct);
        Normalize(query);
        var options = await _options.BuildAsync(scope, ct);
        if (!options.CanSeeOthers)
        {
            query.OwnerUserId = null;
            query.TeamId = null;
        }
        var perColumn = (await _settings.GetAsync(ct)).BoardCardsPerColumn;
        var board = await _pipeline.GetBoardAsync(query, scope, perColumn, ct);
        return View(new LeadBoardViewModel { Query = query, Board = board, Options = options, PerColumn = perColumn });
    }

    /// <summary>Drag and drop target. JSON in, JSON out. A Lost stage requires lostReasonId (the client opens the reason dialog first).</summary>
    [HttpPost, ValidateAntiForgeryToken]
    [HasPermission(Permissions.Leads.Edit)]
    public async Task<IActionResult> Move([FromForm] int leadId, [FromForm] int stageId, [FromForm] int? lostReasonId, [FromForm] string? note, CancellationToken ct = default)
    {
        var scope = await this.GetLeadScopeAsync(ct);
        var result = await _pipeline.MoveToStageAsync(leadId, stageId, lostReasonId, note, scope, this.CurrentUserId(), ct);
        if (!result.Success)
            return Json(new { ok = false, error = _l[result.ErrorKey ?? "leads.err.notFound"], needsReason = result.ErrorKey == "leads.err.lostReasonRequired" });
        return Json(new { ok = true });
    }

    /// <summary>More cards of one stage (same filter + scope as the board). Cards are server-rendered and HTML-encoded.</summary>
    [HttpGet]
    public async Task<IActionResult> Column([FromQuery] LeadSearchQuery query, int stageId, int skip = 0, int take = 30, CancellationToken ct = default)
    {
        var scope = await this.GetLeadScopeAsync(ct);
        Normalize(query);
        var (items, total) = await _pipeline.GetColumnAsync(stageId, query, scope, skip, take, ct);
        var html = items.Count == 0 ? string.Empty : await _renderer.RenderAsync(HttpContext, "~/Areas/Admin/Views/LeadBoard/_LeadCards.cshtml",
                new LeadCardsModel(items, await _lookup.GetStagesAsync(false, ct), _permission.Can(Permissions.Leads.Edit)));
        return Json(new { ok = true, total, count = items.Count, html });
    }

    private static void Normalize(LeadSearchQuery q)
    {
        q.IncludeMerged = false;
        q.Page = 1;
        q.StageIds = null;
        q.StageType = null;
    }
}
