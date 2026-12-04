using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;

namespace BakkahHolding.Web.Helpers;

/// <summary>
/// LM1: the old inquiry screens (Consults, Contacts, Agent inquiries) now lead to the unified lead screens. A visitor is redirected (always a temporary 302: the decision depends on the user permissions and must never be cached)
/// only when they hold <c>leads.view.own</c> (otherwise the old screen keeps working for them, so nobody is locked out) and, for a
/// detail page, only when the row already became a lead. Where the lead page lives is a plain path so this works whatever the
/// lead controllers are called.
/// </summary>
public static class LeadLegacyRedirect
{
    private const string ListPath = "/Admin/Leads";

    /// <summary>Redirect to the lead list (optionally with the free-text filter), or null when the user may not see leads.</summary>
    public static async Task<IActionResult?> ToListAsync(ControllerBase controller, string? search = null)
    {
        if (!await CanViewLeadsAsync(controller)) return null;
        var url = string.IsNullOrWhiteSpace(search) ? ListPath : ListPath + "?Q=" + Uri.EscapeDataString(search.Trim());
        return controller.Redirect(url);
    }

    /// <summary>Redirect to the lead that holds the legacy row, or null (old screen) when it is not a lead yet or the user may not see leads.</summary>
    public static async Task<IActionResult?> ToLeadAsync(ControllerBase controller, bool isConsult, int legacyId)
    {
        if (!await CanViewLeadsAsync(controller)) return null;
        var lookup = controller.HttpContext.RequestServices.GetRequiredService<ILeadLegacyLookup>();
        var ct = controller.HttpContext.RequestAborted;
        var leadId = isConsult ? await lookup.FindLeadIdByConsultAsync(legacyId, ct) : await lookup.FindLeadIdByContactAsync(legacyId, ct);
        var scope = await controller.GetLeadScopeAsync(ct);
        if (leadId.HasValue)
        {
            // Out of the viewer's lead scope: the same answer as "no such row" (no IDOR through the old screens).
            var leads = controller.HttpContext.RequestServices.GetRequiredService<ILeadService>();
            return await leads.GetAsync(leadId.Value, scope, ct) != null
                ? controller.Redirect(ListPath + "/Details/" + leadId.Value)
                : controller.NotFound();
        }
        // A row that is not a lead yet cannot be checked against a scope: only a viewer of ALL leads still sees the old screen.
        return scope.Level == LeadScopeLevel.All ? null : controller.NotFound();
    }

    /// <summary>
    /// Guard for the old screens' MUTATING actions (mark read, reply, delete ...). A viewer who works with leads never changes the legacy
    /// row directly: the row must be inside their lead scope (else 404) and, once it is a lead, the action belongs to the lead page
    /// (replies and deletes there are checked by leads.edit / leads.delete and written to the timeline and the audit log).
    /// Null = the legacy permission alone applies (people without any lead permission keep the old behaviour).
    /// </summary>
    public static async Task<IActionResult?> GuardWriteAsync(ControllerBase controller, bool isConsult, int legacyId)
    {
        if (!await CanViewLeadsAsync(controller)) return null;
        var lookup = controller.HttpContext.RequestServices.GetRequiredService<ILeadLegacyLookup>();
        var ct = controller.HttpContext.RequestAborted;
        var leadId = isConsult ? await lookup.FindLeadIdByConsultAsync(legacyId, ct) : await lookup.FindLeadIdByContactAsync(legacyId, ct);
        var scope = await controller.GetLeadScopeAsync(ct);
        if (!leadId.HasValue) return scope.Level == LeadScopeLevel.All ? null : controller.NotFound();

        var leads = controller.HttpContext.RequestServices.GetRequiredService<ILeadService>();
        if (await leads.GetAsync(leadId.Value, scope, ct) == null) return controller.NotFound();
        return controller.Redirect(ListPath + "/Details/" + leadId.Value);
    }

    /// <summary>True when the viewer works with leads (holds a lead view permission).</summary>
    public static Task<bool> IsLeadViewerAsync(ControllerBase controller) => CanViewLeadsAsync(controller);

    /// <summary>Legacy ids that already are leads (they may only be deleted from the lead page).</summary>
    public static async Task<HashSet<int>> ContactsThatAreLeadsAsync(ControllerBase controller, IEnumerable<int> contactIds)
    {
        var lookup = controller.HttpContext.RequestServices.GetRequiredService<ILeadLegacyLookup>();
        var result = new HashSet<int>();
        foreach (var id in contactIds.Distinct().Take(500))
            if (await lookup.FindLeadIdByContactAsync(id, controller.HttpContext.RequestAborted) != null) result.Add(id);
        return result;
    }

    private static async Task<bool> CanViewLeadsAsync(ControllerBase controller)
    {
        var permissions = controller.HttpContext.RequestServices.GetRequiredService<IPermissionService>();
        return await permissions.HasPermissionAsync(controller.User, Permissions.Leads.ViewOwn)
            || await permissions.HasPermissionAsync(controller.User, Permissions.Leads.ViewTeam)
            || await permissions.HasPermissionAsync(controller.User, Permissions.Leads.ViewAll);
    }
}
