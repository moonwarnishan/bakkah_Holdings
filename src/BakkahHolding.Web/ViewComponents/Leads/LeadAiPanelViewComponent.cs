using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewComponents;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Web.Helpers;
using BakkahHolding.Web.ViewModels.Ai;

namespace BakkahHolding.Web.ViewComponents.Leads;

/// <summary>
/// AI panel of the lead detail page (owner LM6): summary, suggested reply (English / Bangla), next best action, score assist, translate.
/// Renders nothing when AI is off, the user lacks ai.use, or the lead is not visible to the viewer (loaded ONLY through
/// ILeadService.GetAsync(id, scope), so an out-of-scope lead behaves like a missing one). The component only offers buttons;
/// the AiAssist endpoints re-check every rule, and nothing here sends or saves anything.
/// Invoke: <c>@await Component.InvokeAsync("LeadAiPanel", new { leadId = Model.Id })</c>.
/// </summary>
public sealed class LeadAiPanelViewComponent : ViewComponent
{
    private readonly ILeadService _leads;
    private readonly IAiSettingsService _settings;
    private readonly IPermissionService _permissions;

    public LeadAiPanelViewComponent(ILeadService leads, IAiSettingsService settings, IPermissionService permissions)
    {
        _leads = leads;
        _settings = settings;
        _permissions = permissions;
    }

    public async Task<IViewComponentResult> InvokeAsync(int leadId)
    {
        var empty = new HtmlContentViewComponentResult(HtmlString.Empty);
        var user = UserClaimsPrincipal;
        if (leadId <= 0 || user.Identity?.IsAuthenticated != true || !_permissions.Has(user, Permissions.Ai.Use)) return empty;

        var s = await _settings.GetAsync(HttpContext.RequestAborted);
        if (!s.Enabled || !s.Providers.TryGetValue(s.ActiveProvider, out var cfg) || !cfg.HasApiKey || string.IsNullOrWhiteSpace(cfg.Model ?? cfg.Deployment)) return empty;

        bool On(AiFeature f) => s.Features.TryGetValue(f, out var v) && v;
        var model = new
        {
            Summary = On(AiFeature.Summary), Reply = On(AiFeature.SuggestReply), Next = On(AiFeature.NextBestAction),
            Score = On(AiFeature.ScoreAssist), Translate = On(AiFeature.Translate)
        };
        if (!model.Summary && !model.Reply && !model.Next && !model.Score && !model.Translate) return empty;

        var scope = await HttpContext.GetLeadScopeAsync(user, HttpContext.RequestAborted);
        var lead = await _leads.GetAsync(leadId, scope, HttpContext.RequestAborted);
        if (lead == null || lead.AnonymizedAt != null) return empty;

        return View(new LeadAiPanelModel
        {
            LeadId = lead.Id,
            LeadReference = lead.ReferenceNo,
            ReplyLanguage = lead.PreferredLanguage == "bn" ? "bn" : "en",
            CanSummary = model.Summary,
            CanReply = model.Reply,
            CanNextAction = model.Next,
            CanScore = model.Score,
            CanTranslate = model.Translate,
            CanApplyScore = _permissions.Has(user, Permissions.Leads.Edit)
        });
    }
}
