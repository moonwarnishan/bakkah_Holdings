using System.ComponentModel.DataAnnotations;
using BakkahHolding.Domain.Common;

namespace BakkahHolding.Domain.Entities;

public class TeamGroup : BaseEntity
{
    [Required, StringLength(100)] public string Slug { get; set; } = string.Empty;
    [Required, StringLength(200)] public string NameEn { get; set; } = string.Empty;
    [StringLength(200)] public string? NameBn { get; set; }
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;

    public virtual ICollection<TeamMember> Members { get; set; } = new List<TeamMember>();

    public string Name(string? lang) => Bilingual.Pick(lang, NameEn, NameBn);
}

public class TeamMember : BaseEntity
{
    [Required, StringLength(150)] public string Slug { get; set; } = string.Empty;
    [Required, StringLength(200)] public string NameEn { get; set; } = string.Empty;
    [StringLength(200)] public string? NameBn { get; set; }
    [StringLength(200)] public string? RoleEn { get; set; }
    [StringLength(200)] public string? RoleBn { get; set; }

    public int TeamGroupId { get; set; }
    public virtual TeamGroup? Group { get; set; }

    public int SortOrder { get; set; }
    [StringLength(500)] public string? Photo { get; set; }

    /// <summary>Paragraphs separated by a blank line.</summary>
    public string? BioParagraphsEn { get; set; }
    public string? BioParagraphsBn { get; set; }
    /// <summary>One bullet per line.</summary>
    public string? BioBulletsEn { get; set; }
    public string? BioBulletsBn { get; set; }

    [StringLength(500)] public string? LinkedIn { get; set; }
    [StringLength(200)] public string? Email { get; set; }
    public bool IsActive { get; set; } = true;

    public string Name(string? lang) => Bilingual.Pick(lang, NameEn, NameBn);
    public string? Role(string? lang) => Bilingual.Pick(lang, RoleEn, RoleBn);
    public string? BioParagraphs(string? lang) => Bilingual.Pick(lang, BioParagraphsEn, BioParagraphsBn);
    public string? BioBullets(string? lang) => Bilingual.Pick(lang, BioBulletsEn, BioBulletsBn);
}
