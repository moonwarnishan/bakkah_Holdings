using System.ComponentModel.DataAnnotations;
using BakkahHolding.Domain.Common;
using BakkahHolding.Domain.Enums;

namespace BakkahHolding.Domain.Entities;

/// <summary>Admin-defined ordered pipeline stage (bilingual). Type decides open / won / lost behaviour.</summary>
public class LeadStage : BaseEntity
{
    /// <summary>Stable machine code (new, contacted, won ...). Unique; seeded stages are IsSystem.</summary>
    [Required, StringLength(40)] public string Code { get; set; } = string.Empty;
    [Required, StringLength(100)] public string NameEn { get; set; } = string.Empty;
    [StringLength(100)] public string? NameBn { get; set; }
    public LeadStageType Type { get; set; } = LeadStageType.Open;
    public int SortOrder { get; set; }
    /// <summary>Design token name, one of: neutral, info, primary, success, warning, danger. Never a hex value.</summary>
    [StringLength(20)] public string ColorToken { get; set; } = "neutral";
    /// <summary>The stage new leads start in (exactly one active Open stage).</summary>
    public bool IsDefault { get; set; }
    /// <summary>0..100, used by the forecast (won = 100, lost = 0 by convention).</summary>
    public int WinProbability { get; set; }
    public bool IsActive { get; set; } = true;
    public bool IsSystem { get; set; }

    public string Name(string? lang) => Bilingual.Pick(lang, NameEn, NameBn);
}

public class LeadSource : BaseEntity
{
    /// <summary>Stable code used by code paths: see LeadSourceCodes.</summary>
    [Required, StringLength(40)] public string Code { get; set; } = string.Empty;
    [Required, StringLength(100)] public string NameEn { get; set; } = string.Empty;
    [StringLength(100)] public string? NameBn { get; set; }
    public LeadSourceKind Kind { get; set; } = LeadSourceKind.Other;
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
    public bool IsSystem { get; set; }

    public string Name(string? lang) => Bilingual.Pick(lang, NameEn, NameBn);
}

public class LeadLostReason : BaseEntity
{
    [Required, StringLength(100)] public string NameEn { get; set; } = string.Empty;
    [StringLength(100)] public string? NameBn { get; set; }
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;

    public string Name(string? lang) => Bilingual.Pick(lang, NameEn, NameBn);
}

public class LeadTag : BaseEntity
{
    [Required, StringLength(60)] public string NameEn { get; set; } = string.Empty;
    [StringLength(60)] public string? NameBn { get; set; }
    [StringLength(20)] public string ColorToken { get; set; } = "neutral";
    public bool IsActive { get; set; } = true;

    public string Name(string? lang) => Bilingual.Pick(lang, NameEn, NameBn);
}

/// <summary>Lead to tag link (composite key LeadId + TagId).</summary>
public class LeadTagMap
{
    public int LeadId { get; set; }
    public virtual Lead? Lead { get; set; }
    public int TagId { get; set; }
    public virtual LeadTag? Tag { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    [StringLength(450)] public string? CreatedByUserId { get; set; }
}

/// <summary>A sales team. Drives the view.team visibility scope and team round-robin.</summary>
public class LeadTeam : BaseEntity
{
    [Required, StringLength(100)] public string NameEn { get; set; } = string.Empty;
    [StringLength(100)] public string? NameBn { get; set; }
    /// <summary>The team manager sees all leads of the team (view.team) and may be an escalation target.</summary>
    [StringLength(450)] public string? ManagerUserId { get; set; }
    public bool IsActive { get; set; } = true;

    public virtual ICollection<LeadTeamMember> Members { get; set; } = new List<LeadTeamMember>();

    public string Name(string? lang) => Bilingual.Pick(lang, NameEn, NameBn);
}

public class LeadTeamMember
{
    public int TeamId { get; set; }
    public virtual LeadTeam? Team { get; set; }
    [Required, StringLength(450)] public string UserId { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>A user's saved lead-list filter (LM2). FilterJson is a serialized LeadSearchQuery.</summary>
public class LeadSavedView : BaseEntity
{
    [Required, StringLength(450)] public string UserId { get; set; } = string.Empty;
    [Required, StringLength(100)] public string Name { get; set; } = string.Empty;
    [Required] public string FilterJson { get; set; } = "{}";
    /// <summary>Shared views are visible to everyone who can open the lead list (the filter is still scoped server-side).</summary>
    public bool IsShared { get; set; }
}
