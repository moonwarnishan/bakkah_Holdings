using System.ComponentModel.DataAnnotations;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Enums;

namespace BakkahHolding.Web.ViewModels.LeadTasks;

/// <summary>Posted by the add / edit task forms. DueLocal is business time from a datetime-local input.</summary>
public sealed class LeadTaskForm
{
    public int LeadId { get; set; }

    [Required, StringLength(300)]
    public string Title { get; set; } = string.Empty;

    [StringLength(2000)]
    public string? Description { get; set; }

    public LeadTaskType Type { get; set; } = LeadTaskType.FollowUp;
    public LeadTaskPriority Priority { get; set; } = LeadTaskPriority.Normal;

    [Required, StringLength(20)]
    public string DueLocal { get; set; } = string.Empty;

    /// <summary>Empty = no reminder, 0 = at due time.</summary>
    public int? ReminderMinutesBefore { get; set; } = 0;

    /// <summary>Empty = the signed-in user.</summary>
    [StringLength(450)]
    public string? AssignedToUserId { get; set; }

    [StringLength(500)]
    public string? ReturnUrl { get; set; }
}

public sealed record LeadTaskUserOption(string UserId, string DisplayName);

/// <summary>One table row of a task (partial Views/Shared/LeadTasks/_TaskRow). ReturnUrl is where the action sends the user back (local only).</summary>
public sealed record LeadTaskRowModel(LeadTaskItem Item, string ReturnUrl, bool ShowLead, bool CanEdit);

/// <summary>A table of tasks (partial Views/Shared/LeadTasks/_TaskTable). EmptyKey is the localizer key shown when there are none.</summary>
public sealed record LeadTaskTableModel(IReadOnlyList<LeadTaskItem> Items, string ReturnUrl, bool ShowLead, bool CanEdit, string EmptyKey);

public sealed class LeadMyDayViewModel
{
    public required LeadMyDay Data { get; init; }
    public int StaleDays { get; init; }
}

public sealed class LeadTaskListViewModel
{
    public required PagedList<LeadTaskItem> Result { get; init; }
    /// <summary>"me" (default) or "all" (everything inside the viewer scope) or a user id.</summary>
    public string Assignee { get; init; } = "me";
    public LeadTaskStatus? Status { get; init; }
    public bool? Overdue { get; init; }
    public string? From { get; init; }
    public string? To { get; init; }
    /// <summary>Empty for viewers whose scope is only their own leads.</summary>
    public IReadOnlyList<LeadTaskUserOption> Users { get; init; } = Array.Empty<LeadTaskUserOption>();
}

public sealed class LeadTaskEditViewModel
{
    public required int TaskId { get; init; }
    public required string LeadReference { get; init; }
    public required string LeadName { get; init; }
    public required LeadTaskForm Form { get; init; }
    public IReadOnlyList<LeadTaskUserOption> Users { get; init; } = Array.Empty<LeadTaskUserOption>();
}

/// <summary>Model of the LeadTasksPanel view component (lead detail tab).</summary>
public sealed class LeadTasksPanelViewModel
{
    public required int LeadId { get; init; }
    public required IReadOnlyList<LeadTaskItem> Items { get; init; }
    public required LeadTaskForm NewTask { get; init; }
    public IReadOnlyList<LeadTaskUserOption> Users { get; init; } = Array.Empty<LeadTaskUserOption>();
    public required string ReturnUrl { get; init; }
}

public sealed class LeadSlaSettingsForm
{
    [Range(0, 525600)] public int SlaMinutes { get; set; }
    [Range(0, 525600)] public int SlaEscalationMinutes { get; set; }
    [Range(0, 3650)] public int StaleDays { get; set; }
    public bool EmailNotificationsEnabled { get; set; }
    public bool NotifyManagersOnUnassigned { get; set; }
    [StringLength(450)] public string? EscalationUserId { get; set; }
}

public sealed class LeadSlaSettingsViewModel
{
    public required LeadSlaSettingsForm Form { get; init; }
    public IReadOnlyList<LeadTaskUserOption> Users { get; init; } = Array.Empty<LeadTaskUserOption>();
}
