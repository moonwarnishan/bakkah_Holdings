using BakkahHolding.Domain.Entities;

namespace BakkahHolding.Application.Interfaces;

public interface IAgentDashboardService
{
    /// <summary>
    /// Finds the Agent profile linked to the given user's email, auto-creating one if it
    /// doesn't exist yet. WasCreated is true only when this call created the profile (so the
    /// caller knows whether it needs to link the new Agent.Id back onto the ApplicationUser).
    /// </summary>
    Task<(Agent Agent, bool WasCreated)> GetOrCreateAgentProfileAsync(string? firstName, string? lastName, string? email, string? phone);

    Task<AgentDashboardStats> GetDashboardStatsAsync(int agentId);
}

public class AgentDashboardStats
{
    public int TotalProperties { get; set; }
    public int ActiveProperties { get; set; }
    public int FeaturedProperties { get; set; }
    public int TotalInquiries { get; set; }
    public int UnreadInquiries { get; set; }
    public List<Property> RecentProperties { get; set; } = new();
    public List<Contact> RecentInquiries { get; set; } = new();
}
