using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Web.Helpers;
using BakkahHolding.Web.Security;
using BakkahHolding.Web.Services.Ai;

namespace BakkahHolding.Web.Areas.Admin.Controllers;

public sealed class AiLeadRequest
{
    public int LeadId { get; set; }
    [StringLength(5)] public string? Language { get; set; }
    /// <summary>Optional hint for a reply ("confirm the site visit"). Treated as a hint only and sanitised.</summary>
    [StringLength(300)] public string? Intent { get; set; }
}

public sealed class AiTextRequest
{
    [StringLength(20000)] public string? Text { get; set; }
    [StringLength(5)] public string? Language { get; set; }
}

/// <summary>
/// JSON endpoints behind the lead AI panel and the quick-add extract box. They only return SUGGESTIONS: nothing here sends an email or
/// changes a lead. Permission ai.use, antiforgery header, per-user rate limit, lead visibility through the scope, answers never cached.
/// Reply shape: <c>{ ok, text, error }</c> (error is already localized).
/// </summary>
[Area(AppConstants.Areas.Admin)]
[HasPermission(Permissions.Ai.Use)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class AiAssistController : Controller
{
    private readonly IAiTextService _ai;
    private readonly AiUserThrottle _throttle;
    private readonly ILocalizer _l;
    private readonly IViewPermission _permission;

    public AiAssistController(IAiTextService ai, AiUserThrottle throttle, ILocalizer localizer, IViewPermission permission)
    {
        _ai = ai;
        _throttle = throttle;
        _l = localizer;
        _permission = permission;
    }

    [HttpPost, ValidateAntiForgeryToken, RequestSizeLimit(16 * 1024)]
    public async Task<IActionResult> Summary([FromBody] AiLeadRequest? request, CancellationToken ct = default)
    {
        if (Gate(request?.LeadId > 0 ? request : null) is { } early) return early;
        var scope = await this.GetLeadScopeAsync(ct);
        return Reply(await _ai.SummarizeLeadAsync(request!.LeadId, scope, this.CurrentUserId(), request.Language ?? _l.Language, ct));
    }

    [HttpPost, ValidateAntiForgeryToken, RequestSizeLimit(16 * 1024)]
    public async Task<IActionResult> SuggestReply([FromBody] AiLeadRequest? request, CancellationToken ct = default)
    {
        if (Gate(request?.LeadId > 0 ? request : null) is { } early) return early;
        var scope = await this.GetLeadScopeAsync(ct);
        return Reply(await _ai.SuggestReplyAsync(request!.LeadId, scope, this.CurrentUserId(), request.Language ?? "en", request.Intent, ct));
    }

    [HttpPost, ValidateAntiForgeryToken, RequestSizeLimit(16 * 1024)]
    public async Task<IActionResult> NextAction([FromBody] AiLeadRequest? request, CancellationToken ct = default)
    {
        if (Gate(request?.LeadId > 0 ? request : null) is { } early) return early;
        var scope = await this.GetLeadScopeAsync(ct);
        return Reply(await _ai.NextBestActionAsync(request!.LeadId, scope, this.CurrentUserId(), request.Language ?? _l.Language, ct));
    }

    /// <summary>Suggests a score and temperature. Applying it is a separate, permission-checked POST to LeadScore/SetManual.</summary>
    [HttpPost, ValidateAntiForgeryToken, RequestSizeLimit(16 * 1024)]
    public async Task<IActionResult> Score([FromBody] AiLeadRequest? request, CancellationToken ct = default)
    {
        if (Gate(request?.LeadId > 0 ? request : null) is { } early) return early;
        var scope = await this.GetLeadScopeAsync(ct);
        var r = await _ai.SuggestScoreAsync(request!.LeadId, scope, this.CurrentUserId(), ct);
        if (!r.Success) return Json(new { ok = false, error = _l[r.ErrorKey ?? "ai.err.failed"] });
        return Json(new { ok = true, score = r.SuggestedScore, temperature = r.SuggestedTemperature?.ToString(), reason = r.Reason });
    }

    [HttpPost, ValidateAntiForgeryToken, RequestSizeLimit(64 * 1024)]
    public async Task<IActionResult> Extract([FromBody] AiTextRequest? request, CancellationToken ct = default)
    {
        if (!_permission.Can(Permissions.Leads.Create)) return Forbid();
        if (Gate(request?.Text is { Length: > 0 } ? request : null) is { } early) return early;
        var r = await _ai.ExtractLeadFieldsAsync(request!.Text!, this.CurrentUserId(), ct);
        if (!r.Success) return Json(new { ok = false, error = _l[r.ErrorKey ?? "ai.err.failed"] });
        return Json(new
        {
            ok = true,
            fields = new
            {
                name = r.Name,
                phone = r.Phone,
                email = r.Email,
                message = r.Message,
                interestType = r.InterestType?.ToString(),
                preferredArea = r.PreferredArea,
                budgetMin = r.BudgetMin,
                budgetMax = r.BudgetMax,
                language = r.Language
            }
        });
    }

    [HttpPost, ValidateAntiForgeryToken, RequestSizeLimit(32 * 1024)]
    public async Task<IActionResult> Translate([FromBody] AiTextRequest? request, CancellationToken ct = default)
    {
        if (!(_permission.Can(Permissions.Leads.ViewOwn) || _permission.Can(Permissions.Leads.ViewTeam) || _permission.Can(Permissions.Leads.ViewAll))) return Forbid();
        if (Gate(request?.Text is { Length: > 0 } ? request : null) is { } early) return early;
        return Reply(await _ai.TranslateAsync(request!.Text!, request.Language ?? "en", this.CurrentUserId(), ct));
    }

    // ------------------------------------------------------------------------------------------------

    /// <summary>Bad body = 400; too many calls = 429. Null when the call may proceed.</summary>
    private IActionResult? Gate(object? validRequest)
    {
        if (validRequest == null || !ModelState.IsValid)
            return BadRequest(new { ok = false, error = _l["ai.ui.err.invalid"] });
        if (!_throttle.TryAcquire(this.CurrentUserId()))
            return StatusCode(StatusCodes.Status429TooManyRequests, new { ok = false, error = _l["ai.ui.err.tooMany"] });
        return null;
    }

    private IActionResult Reply(AiTextResult r) =>
        r.Success
            ? Json(new { ok = true, text = r.Text, warning = r.HasLinks ? _l["ai.ui.warn.links"] : null })
            : Json(new { ok = false, error = _l[r.ErrorKey ?? "ai.err.failed"] });
}
