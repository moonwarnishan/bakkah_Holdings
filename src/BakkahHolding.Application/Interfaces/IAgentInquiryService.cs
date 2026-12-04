using BakkahHolding.Domain.Entities;

namespace BakkahHolding.Application.Interfaces;

public interface IAgentInquiryService
{
    /// <summary>
    /// Finds the Agent profile linked to the given user's email, auto-creating one if it
    /// doesn't exist yet. WasCreated is true only when this call created the profile (so the
    /// caller knows whether it needs to link the new Agent.Id back onto the ApplicationUser).
    /// </summary>
    Task<(Agent Agent, bool WasCreated)> GetOrCreateAgentProfileAsync(string? firstName, string? lastName, string? email, string? phone);

    Task<(List<Contact> Inquiries, int TotalItems, int TotalPages)> GetInquiriesAsync(int agentId, bool? isRead, int page, int pageSize);

    /// <summary>
    /// Fetches an inquiry scoped to the given agent, marking it read as a side effect if found unread.
    /// </summary>
    Task<Contact?> GetInquiryAndMarkReadAsync(int id, int agentId);

    Task MarkAsReadAsync(int id, int agentId);

    /// <summary>
    /// Soft-deletes the inquiry if it exists and belongs to the agent. Returns false if not found/not owned.
    /// </summary>
    Task<bool> DeleteInquiryAsync(int id, int agentId, string? deletedBy);
}
