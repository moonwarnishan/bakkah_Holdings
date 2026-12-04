using BakkahHolding.Domain.Entities;

namespace BakkahHolding.Application.Interfaces;

// End user's own dashboard: featured content shown on their landing page plus their
// saved (favorited) properties.
public interface IUserDashboardService
{
    Task<UserDashboardOverview> GetDashboardOverviewAsync();

    Task<List<Property>> GetSavedPropertiesAsync(string userId);

    /// <summary>Numbers for the user's dashboard tiles.</summary>
    Task<UserDashboardCounts> GetCountsAsync(string userId, int? agentProfileId);
}

public class UserDashboardOverview
{
    public List<Property> FeaturedProperties { get; set; } = new();
    public List<Blog> RecentBlogs { get; set; } = new();
}
 public class UserDashboardCounts
{
    public int SavedProperties { get; set; }
    public int UnreadMessages { get; set; }
    public int TotalMessages { get; set; }
    public int MyListings { get; set; }
    public int PendingListings { get; set; }
}
