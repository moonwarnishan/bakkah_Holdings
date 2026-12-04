using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Web.Helpers;
using BakkahHolding.Web.Security;
using BakkahHolding.Web.Services.LeadJobs;
using BakkahHolding.Web.ViewModels.LeadTasks;

namespace BakkahHolding.Web.Areas.Admin.Controllers;

/// <summary>
/// LM3: lead tasks and follow-ups (my day, all tasks, create / edit / complete / reopen / cancel / delete).
/// Every action is permission protected and every lead or task is loaded through a LeadScope: a task of a lead the
/// user may not see behaves exactly like a missing task.
/// </summary>
[Area(AppConstants.Areas.Admin)]
public class LeadTasksController : Controller
{
    private const string TasksUrl = "/Admin/LeadTasks";

    private readonly ILeadTaskService _tasks;
    private readonly ILeadService _leads;
    private readonly ILeadSettingsService _settings;
    private readonly ILeadAssignmentService _assignment;
    private readonly ILocalizer _l;

    public LeadTasksController(
        ILeadTaskService tasks, ILeadService leads, ILeadSettingsService settings, ILeadAssignmentService assignment, ILocalizer localizer)
    {
        _tasks = tasks;
        _leads = leads;
        _settings = settings;
        _assignment = assignment;
        _l = localizer;
    }

    // ---------------------------------------------------------------- my day

    [HttpGet, HasPermission(Permissions.Leads.ViewOwn, Permissions.Leads.ViewTeam, Permissions.Leads.ViewAll)]
    public async Task<IActionResult> Index(CancellationToken ct = default)
    {
        var scope = await this.GetLeadScopeAsync(ct);
        var data = await _tasks.GetMyDayAsync(this.CurrentUserId(), scope, ct);
        var settings = await _settings.GetAsync(ct);
        return View(new LeadMyDayViewModel { Data = data, StaleDays = settings.StaleDays });
    }

    // ---------------------------------------------------------------- all tasks

    [HttpGet, HasPermission(Permissions.Leads.ViewOwn, Permissions.Leads.ViewTeam, Permissions.Leads.ViewAll)]
    public async Task<IActionResult> All(string? assignee, LeadTaskStatus? status, bool? overdue, [FromQuery(Name = "from")] string? fromDate, [FromQuery(Name = "to")] string? toDate, int page = 1,
        CancellationToken ct = default)
    {
        var scope = await this.GetLeadScopeAsync(ct);
        var me = this.CurrentUserId();
        var who = string.IsNullOrWhiteSpace(assignee) ? "me" : assignee.Trim();

        var query = new LeadTaskQuery
        {
            Status = status is { } s && Enum.IsDefined(s) ? s : null,
            Overdue = overdue,
            Page = Math.Max(1, page),
            PageSize = 25
        };
        if (who == "me") query.AssignedToUserId = me;
        else if (who != "all") query.AssignedToUserId = who; // still constrained by the scope inside the service

        if (LeadTaskTime.TryParseLocalDate(fromDate, out var fromUtc)) query.DueFromUtc = fromUtc;
        if (LeadTaskTime.TryParseLocalDate(toDate, out var toUtc)) query.DueToUtc = toUtc.AddDays(1);

        var result = await _tasks.SearchAsync(query, scope, ct);
        return View(new LeadTaskListViewModel
        {
            Result = result,
            Assignee = who,
            Status = query.Status,
            Overdue = overdue,
            From = fromDate,
            To = toDate,
            Users = scope.Level is LeadScopeLevel.Team or LeadScopeLevel.All ? await UserOptionsAsync(scope, ct) : Array.Empty<LeadTaskUserOption>()
        });
    }

    // ---------------------------------------------------------------- create / edit

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.Leads.Edit)]
    public async Task<IActionResult> Create(LeadTaskForm form, CancellationToken ct = default)
    {
        var fallback = "/Admin/Leads/Details/" + form.LeadId;
        var back = this.SafeReturnUrl(form.ReturnUrl, fallback);

        if (!ModelState.IsValid || !LeadTaskTime.TryParseLocalDateTime(form.DueLocal, out var dueUtc))
        {
            TempData["Error"] = "leads.tasks.err.invalid";
            return LocalRedirect(back);
        }

        var scope = await this.GetLeadScopeAsync(ct);
        var result = await _tasks.CreateAsync(ToInput(form, dueUtc), scope, this.CurrentUserId(), ct);
        if (result.Success) TempData["Success"] = "leads.tasks.flash.created";
        else TempData["Error"] = result.ErrorKey;
        return LocalRedirect(back);
    }

    [HttpGet, HasPermission(Permissions.Leads.Edit)]
    public async Task<IActionResult> Edit(int id, CancellationToken ct = default)
    {
        var scope = await this.GetLeadScopeAsync(ct);
        var model = await BuildEditModelAsync(id, scope, null, ct);
        return model == null ? NotFound() : View(model);
    }

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.Leads.Edit)]
    public async Task<IActionResult> Edit(int id, LeadTaskForm form, CancellationToken ct = default)
    {
        var scope = await this.GetLeadScopeAsync(ct);
        var task = await _tasks.GetAsync(id, scope, ct);
        if (task == null) return NotFound();

        var parsed = LeadTaskTime.TryParseLocalDateTime(form.DueLocal, out var dueUtc);
        if (!parsed) ModelState.AddModelError(nameof(form.DueLocal), _l["leads.tasks.err.dueInvalid"]);

        if (ModelState.IsValid)
        {
            form.LeadId = task.LeadId; // never trust the posted lead id
            var result = await _tasks.UpdateAsync(id, ToInput(form, dueUtc), scope, this.CurrentUserId(), ct);
            if (result.Success)
            {
                TempData["Success"] = "leads.tasks.flash.updated";
                return LocalRedirect(this.SafeReturnUrl(form.ReturnUrl, TasksUrl));
            }
            ModelState.AddModelError(string.Empty, _l[result.ErrorKey ?? "leads.tasks.err.invalid"]);
        }

        var model = await BuildEditModelAsync(id, scope, form, ct);
        return model == null ? NotFound() : View(model);
    }

    // ---------------------------------------------------------------- state changes

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.Leads.Edit)]
    public async Task<IActionResult> Complete(int id, string? outcome, string? returnUrl, CancellationToken ct = default)
    {
        var scope = await this.GetLeadScopeAsync(ct);
        var result = await _tasks.CompleteAsync(id, outcome, scope, this.CurrentUserId(), ct);
        return Finish(result, "leads.tasks.flash.completed", returnUrl);
    }

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.Leads.Edit)]
    public async Task<IActionResult> Reopen(int id, string? returnUrl, CancellationToken ct = default)
    {
        var scope = await this.GetLeadScopeAsync(ct);
        var result = await _tasks.ReopenAsync(id, scope, this.CurrentUserId(), ct);
        return Finish(result, "leads.tasks.flash.reopened", returnUrl);
    }

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.Leads.Edit)]
    public async Task<IActionResult> Cancel(int id, string? returnUrl, CancellationToken ct = default)
    {
        var scope = await this.GetLeadScopeAsync(ct);
        var result = await _tasks.CancelAsync(id, scope, this.CurrentUserId(), ct);
        return Finish(result, "leads.tasks.flash.cancelled", returnUrl);
    }

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.Leads.Edit)]
    public async Task<IActionResult> Delete(int id, string? returnUrl, CancellationToken ct = default)
    {
        var scope = await this.GetLeadScopeAsync(ct);
        var result = await _tasks.DeleteAsync(id, scope, this.CurrentUserId(), ct);
        return Finish(result, "leads.tasks.flash.deleted", returnUrl);
    }

    // ---------------------------------------------------------------- helpers

    private IActionResult Finish(LeadResult result, string successKey, string? returnUrl)
    {
        if (result.Success) TempData["Success"] = successKey;
        else TempData["Error"] = result.ErrorKey;
        var fallback = result.LeadId is { } leadId ? "/Admin/Leads/Details/" + leadId : TasksUrl;
        // A returnUrl is honoured only when it is local (open redirect guard); otherwise back to the lead or my day.
        return LocalRedirect(this.SafeReturnUrl(returnUrl, result.Success ? fallback : TasksUrl));
    }

    private static LeadTaskInput ToInput(LeadTaskForm form, DateTime dueUtc) => new()
    {
        LeadId = form.LeadId,
        Title = form.Title,
        Description = form.Description,
        Type = form.Type,
        Priority = form.Priority,
        DueAtUtc = dueUtc,
        ReminderMinutesBefore = form.ReminderMinutesBefore,
        AssignedToUserId = string.IsNullOrWhiteSpace(form.AssignedToUserId) ? null : form.AssignedToUserId
    };

    private async Task<LeadTaskEditViewModel?> BuildEditModelAsync(int id, LeadScope scope, LeadTaskForm? posted, CancellationToken ct)
    {
        var task = await _tasks.GetAsync(id, scope, ct);
        if (task == null) return null;

        // The lead must be inside the scope too (an assigned task alone does not open the lead).
        var lead = await _leads.GetAsync(task.LeadId, scope, ct);
        if (lead == null) return null;

        var form = posted ?? new LeadTaskForm
        {
            LeadId = task.LeadId,
            Title = task.Title,
            Description = task.Description,
            Type = task.Type,
            Priority = task.Priority,
            DueLocal = LeadTaskTime.ToInputValue(task.DueAt),
            ReminderMinutesBefore = task.ReminderMinutesBefore,
            AssignedToUserId = task.AssignedToUserId
        };
        form.LeadId = task.LeadId;

        return new LeadTaskEditViewModel
        {
            TaskId = task.Id,
            LeadReference = lead.ReferenceNo,
            LeadName = lead.Name,
            Form = form,
            Users = scope.Level is LeadScopeLevel.Team or LeadScopeLevel.All ? await UserOptionsAsync(scope, ct) : Array.Empty<LeadTaskUserOption>()
        };
    }

    private async Task<IReadOnlyList<LeadTaskUserOption>> UserOptionsAsync(LeadScope scope, CancellationToken ct)
    {
        var users = BakkahHolding.Web.Helpers.LeadAssignableScope.Restrict(await _assignment.GetAssignableUsersAsync(ct), scope);
        return users.Select(u => new LeadTaskUserOption(u.UserId, u.DisplayName)).OrderBy(u => u.DisplayName).ToList();
    }
}
