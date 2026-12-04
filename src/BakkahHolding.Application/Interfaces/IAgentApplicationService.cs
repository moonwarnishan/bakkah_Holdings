using Microsoft.AspNetCore.Http;
using BakkahHolding.Domain.Entities;

namespace BakkahHolding.Application.Interfaces;

// User-facing submit/status-check side of an end user applying to become an agent.
// (The admin-side approval workflow lives in a separate IAgentRequestService.)
public interface IAgentApplicationService
{
    Task<AgentApplication?> GetLatestApplicationForUserAsync(string userId);

    Task<AgentApplicationSubmitResult> SubmitApplicationAsync(string userId, AgentApplicationSubmission submission);
}

public class AgentApplicationSubmission
{
    public string FullName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string PhoneNumber { get; set; } = string.Empty;
    public string Address { get; set; } = string.Empty;
    public string City { get; set; } = string.Empty;
    public string? State { get; set; }
    public string? ZipCode { get; set; }
    public string? LicenseNumber { get; set; }
    public int YearsOfExperience { get; set; }
    public string? Specialization { get; set; }
    public string? Bio { get; set; }

    public IFormFile? NationalIdDocument { get; set; }
    public IFormFile? LicenseDocument { get; set; }
    public IFormFile? ProofOfAddressDocument { get; set; }
    public IFormFile? ProfilePhoto { get; set; }
    public IFormFile? AdditionalDocument { get; set; }
}

public class AgentApplicationSubmitResult
{
    public bool Success { get; set; }
    public string? ErrorMessage { get; set; }
    public AgentApplication? Application { get; set; }
}
