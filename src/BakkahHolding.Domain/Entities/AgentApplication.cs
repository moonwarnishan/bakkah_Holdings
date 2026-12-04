using BakkahHolding.Domain.Common;

namespace BakkahHolding.Domain.Entities;

public class AgentApplication : BaseEntity
{
    public string UserId { get; set; } = string.Empty;

    // Personal Information
    public string FullName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string PhoneNumber { get; set; } = string.Empty;
    public string Address { get; set; } = string.Empty;
    public string City { get; set; } = string.Empty;
    public string? State { get; set; }
    public string? ZipCode { get; set; }

    // Professional Information
    public string? LicenseNumber { get; set; }
    public int YearsOfExperience { get; set; }
    public string? Specialization { get; set; } // e.g., Residential, Commercial, Land
    public string? Bio { get; set; }

    // Documents (file paths)
    public string? NationalIdDocument { get; set; }
    public string? LicenseDocument { get; set; }
    public string? ProofOfAddressDocument { get; set; }
    public string? ProfilePhoto { get; set; }
    public string? AdditionalDocument { get; set; }

    // Application Status
    public AgentApplicationStatus Status { get; set; } = AgentApplicationStatus.Pending;
    public string? AdminNotes { get; set; }
    public string? RejectionReason { get; set; }
    public DateTime? ReviewedAt { get; set; }
    public string? ReviewedByUserId { get; set; }

    // Tracking
    public int SubmissionCount { get; set; } = 1; // How many times submitted (for resubmission tracking)
}

public enum AgentApplicationStatus
{
    Pending,
    UnderReview,
    Approved,
    Rejected
}
