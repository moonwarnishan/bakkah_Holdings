using BakkahHolding.Domain.Entities;

namespace BakkahHolding.Application.Interfaces;

// Note: This service intentionally has no dependency on ApplicationUser/UserManager - those
// types live in the Infrastructure project and cannot be referenced from Application without
// creating a circular project reference (Infrastructure already references Application for
// IUnitOfWork/IRepository). Any Identity-specific orchestration (role assignment, linking a
// user's AgentProfileId, looking up ApplicationUser records) stays in the controller, which
// already has direct access to UserManager<ApplicationUser> - mirroring the existing
// PropertyController pattern of a controller holding a narrow, simple UserManager dependency
// alongside its Application-layer service.
public interface IAgentRequestService
{
    Task<(List<AgentApplication> Applications, int TotalItems, int PendingCount, int UnderReviewCount, int ApprovedCount, int RejectedCount)>
        GetPagedApplicationsAsync(AgentApplicationStatus? status, int page, int pageSize);

    Task<AgentApplication?> GetApplicationByIdAsync(int id);

    Task<(bool Success, string Message)> MarkUnderReviewAsync(int id);

    /// <summary>
    /// Persists the approval workflow (application status, Agent profile create/update, notification).
    /// Does NOT touch Identity - the caller is responsible for role assignment and linking
    /// ApplicationUser.AgentProfileId using the returned AgentId.
    /// </summary>
    Task<(bool Success, string Message, int? AgentId)> ApproveAsync(int id, string? reviewerId, string? adminNotes);

    Task<(bool Success, string Message)> RejectAsync(int id, string? reviewerId, string? rejectionReason, string? adminNotes);
}
