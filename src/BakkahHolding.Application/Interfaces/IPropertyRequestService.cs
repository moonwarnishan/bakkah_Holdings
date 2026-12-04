using BakkahHolding.Domain.Entities;

namespace BakkahHolding.Application.Interfaces;

// Deliberately separate from IPropertyService (which backs the public PropertyController and
// admin Property CRUD) to avoid colliding with that other in-flight work. This service owns the
// admin "pending property review" workflow only. Like IAgentRequestService, it has no dependency
// on ApplicationUser/UserManager (Infrastructure-only types) - the caller resolves the property's
// owning ApplicationUser (via the Agent's email) and passes back just the recipient's user id.
public interface IPropertyRequestService
{
    Task<(List<Property> Properties, int TotalItems, int PendingCount, int ApprovedCount)> GetPagedAsync(
        string? status, int page, int pageSize);

    Task<Property?> GetDetailsAsync(int id);

    /// <summary>
    /// Looks up the property's agent email so the caller can resolve the owning ApplicationUser.
    /// Found=false means the property itself does not exist.
    /// </summary>
    Task<(bool Found, string? AgentEmail)> TryGetOwnerAgentEmailAsync(int id);

    Task<(bool Success, string Message)> ApproveAsync(int id, string? adminNotes, string? ownerUserId);

    Task<(bool Success, string Message)> SendSuggestionAsync(int id, string? suggestion, string? ownerUserId);

    Task<(bool Success, string Message)> RejectAsync(int id, string? reviewerUserName, string? rejectionReason, string? ownerUserId);
}
