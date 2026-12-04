using System.ComponentModel.DataAnnotations;
using BakkahHolding.Domain.Common;

namespace BakkahHolding.Domain.Entities;

public class JobApplication : BaseEntity
{
    public int CareerId { get; set; }
    public virtual Career? Career { get; set; }

    // Personal Info
    [Required(ErrorMessage = "val.full.name.is.required")]
    [StringLength(200, ErrorMessage = "val.full.name.cannot.exceed.200.characters")]
    public string FullName { get; set; } = string.Empty;
    [Required(ErrorMessage = "val.email.is.required")]
    [EmailAddress(ErrorMessage = "val.invalid.email.address")]
    public string Email { get; set; } = string.Empty;
    [Required(ErrorMessage = "val.phone.is.required")]
    [StringLength(20, ErrorMessage = "val.phone.cannot.exceed.20.characters")]
    public string Phone { get; set; } = string.Empty;
    public string? AlternatePhone { get; set; }
    public DateTime? DateOfBirth { get; set; }
    public string? Gender { get; set; }

    // Education
    public string? HighestDegree { get; set; }
    public string? Institution { get; set; }

    // Experience
    [Range(0, 60, ErrorMessage = "val.experience.years.must.be.between.0.and.60")]
    public int? ExperienceYears { get; set; }
    public string? CurrentEmployer { get; set; }
    public string? CurrentPosition { get; set; }

    // Application Details
    public string? ExpectedSalary { get; set; }
    public string? NoticePeriod { get; set; }
    public string? CvPath { get; set; }

    // Status
    public string Status { get; set; } = "Pending";
    public string? AdminNotes { get; set; }
}
