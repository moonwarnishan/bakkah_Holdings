using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewComponents;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Enums;

namespace BakkahHolding.Web.ViewComponents.Leads;

/// <summary>
/// "Paste an email or message" box of the quick-add page (owner LM6). The extracted fields only PRE-FILL the form in the browser;
/// the person reviews them and submits the normal quick-add form. Renders nothing when AI is off, the extract feature is off or the user
/// lacks ai.use. The lead id parameter is ignored (invoke with leadId = 0).
/// Invoke: <c>@await Component.InvokeAsync("LeadAiExtractBox", new { leadId = 0 })</c>.
/// </summary>
public sealed class LeadAiExtractBoxViewComponent : ViewComponent
{
    private readonly IAiSettingsService _settings;
    private readonly IPermissionService _permissions;

    public LeadAiExtractBoxViewComponent(IAiSettingsService settings, IPermissionService permissions)
    {
        _settings = settings;
        _permissions = permissions;
    }

    public async Task<IViewComponentResult> InvokeAsync(int leadId = 0)
    {
        var user = UserClaimsPrincipal;
        if (user.Identity?.IsAuthenticated != true || !_permissions.Has(user, Permissions.Ai.Use) || !_permissions.Has(user, Permissions.Leads.Create))
            return new HtmlContentViewComponentResult(HtmlString.Empty);
        if (!await _settings.IsFeatureAvailableAsync(AiFeature.ExtractFields, HttpContext.RequestAborted))
            return new HtmlContentViewComponentResult(HtmlString.Empty);
        return View();
    }
}
