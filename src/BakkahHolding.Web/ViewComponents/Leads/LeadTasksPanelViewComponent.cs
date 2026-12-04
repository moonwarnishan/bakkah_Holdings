using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewComponents;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Web.Helpers;
using BakkahHolding.Web.Services.LeadJobs;
using BakkahHolding.Web.ViewModels.LeadTasks;

namespace BakkahHolding.Web.ViewComponents.Leads;

/// <summary>
/// LM3: tasks tab of the lead detail page: the lead's tasks plus an add-task form. Renders nothing when the lead is not
/// visible to the viewer. Actions post to LeadTasksController (permission protected there); the buttons are only hidden
/// here for users without leads.edit.
/// Invoked as <c>@await Component.InvokeAsync("LeadTasksPanel", new { leadId = Model.Id })</c>.
/// </summary>
public sealed class LeadTasksPanelViewComponent : ViewComponent
{
    private readonly ILeadVisibility _visibility;
    private readonly ILeadTaskService _tasks;
    private readonly ILeadAssignmentService _assignment;

    public LeadTasksPanelViewComponent(ILeadVisibility visibility, ILeadTaskService tasks, ILeadAssignmentService assignment)
    {
        _visibility = visibility;
        _tasks = tasks;
        _assignment = assignment;
    }

    public async Task<IViewComponentResult> InvokeAsync(int leadId)
    {
        var scope = await HttpContext.GetLeadScopeAsync(UserClaimsPrincipal);
        if (!await _visibility.CanAccessAsync(leadId, scope, HttpContext.RequestAborted))
            return new HtmlContentViewComponentResult(HtmlString.Empty);

        var items = await _tasks.ListForLeadAsync(leadId, scope, HttpContext.RequestAborted);

        IReadOnlyList<LeadTaskUserOption> users = Array.Empty<LeadTaskUserOption>();
        if (scope.Level is LeadScopeLevel.Team or LeadScopeLevel.All)
        {
            var assignable = BakkahHolding.Web.Helpers.LeadAssignableScope.Restrict(await _assignment.GetAssignableUsersAsync(HttpContext.RequestAborted), scope);
            users = assignable.Select(u => new LeadTaskUserOption(u.UserId, u.DisplayName)).OrderBy(u => u.DisplayName).ToList();
        }

        var returnUrl = "/Admin/Leads/Details/" + leadId + "#tasks";
        return View(new LeadTasksPanelViewModel
        {
            LeadId = leadId,
            Items = items,
            Users = users,
            ReturnUrl = returnUrl,
            NewTask = new LeadTaskForm
            {
                LeadId = leadId,
                DueLocal = LeadTaskTime.ToInputValue(LeadTaskTime.DefaultDueUtc()),
                AssignedToUserId = scope.UserId,
                ReturnUrl = returnUrl
            }
        });
    }
}
