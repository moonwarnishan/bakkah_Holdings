using System.ComponentModel.DataAnnotations;
using BakkahHolding.Domain.Common;
using BakkahHolding.Domain.Enums;

namespace BakkahHolding.Domain.Entities;

/// <summary>
/// Rule-based assignment. Rules are evaluated by Priority ascending; the first active rule whose non-null
/// Match* fields all match wins. A rule with no Match* fields is the catch-all (fallback).
/// </summary>
public class LeadAssignmentRule : BaseEntity
{
    [Required, StringLength(150)] public string Name { get; set; } = string.Empty;
    public int Priority { get; set; } = 100;
    public bool IsActive { get; set; } = true;

    public int? MatchSourceId { get; set; }
    public int? MatchPropertyId { get; set; }
    public int? MatchProjectId { get; set; }
    public int? MatchServiceItemId { get; set; }
    public LeadInterestType? MatchInterestType { get; set; }
    /// <summary>Case-insensitive "contains" test against the lead's PreferredArea and the property city/area.</summary>
    [StringLength(200)] public string? MatchAreaContains { get; set; }

    public LeadAssignmentStrategy Strategy { get; set; } = LeadAssignmentStrategy.SpecificUser;
    [StringLength(450)] public string? AssignToUserId { get; set; }
    public int? TeamId { get; set; }
    public virtual LeadTeam? Team { get; set; }
    /// <summary>Position of the last assignee in the ordered pool (round-robin cursor). Updated atomically.</summary>
    public int RoundRobinCursor { get; set; }
    [StringLength(450)] public string? LastAssignedUserId { get; set; }

    [Timestamp] public byte[]? RowVersion { get; set; }

    public virtual ICollection<LeadAssignmentPoolMember> Pool { get; set; } = new List<LeadAssignmentPoolMember>();
}

public class LeadAssignmentPoolMember
{
    public int Id { get; set; }
    public int RuleId { get; set; }
    public virtual LeadAssignmentRule? Rule { get; set; }
    [Required, StringLength(450)] public string UserId { get; set; } = string.Empty;
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>Configurable score rule: when Condition(Param) holds, add Points (may be negative).</summary>
public class LeadScoreRule : BaseEntity
{
    [Required, StringLength(150)] public string NameEn { get; set; } = string.Empty;
    [StringLength(150)] public string? NameBn { get; set; }
    public LeadScoreCondition Condition { get; set; }
    [StringLength(200)] public string? Param { get; set; }
    public int Points { get; set; }
    /// <summary>How many times the rule may apply per lead (activity / duplicate rules). 1 = once.</summary>
    public int MaxApplications { get; set; } = 1;
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;

    public string Name(string? lang) => Bilingual.Pick(lang, NameEn, NameBn);
}
