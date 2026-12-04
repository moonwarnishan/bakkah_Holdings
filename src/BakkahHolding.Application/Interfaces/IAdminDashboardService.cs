using BakkahHolding.Domain.Entities;

namespace BakkahHolding.Application.Interfaces;

public interface IAdminDashboardService
{
    /// <summary>
    /// Aggregates the counts and recent-activity lists shown on the admin dashboard.
    /// Does not include the user count — that comes from ASP.NET Identity's UserManager,
    /// which the Application layer cannot depend on (ApplicationUser lives in Infrastructure).
    /// </summary>
    Task<AdminDashboardStats> GetDashboardStatsAsync();
}

public class AdminDashboardStats
{
    public int TotalProperties { get; set; }
    public int ActiveProperties { get; set; }
    public int FeaturedProperties { get; set; }
    public int TotalAgents { get; set; }
    public int TotalContacts { get; set; }
    public int UnreadContacts { get; set; }
    public int TotalBlogs { get; set; }
    public int PublishedBlogs { get; set; }
    public int TotalNewsletterSubscribers { get; set; }
    public int TotalProjects { get; set; }
    public int TotalTestimonials { get; set; }
    public List<Property> RecentProperties { get; set; } = new();
    public List<Contact> RecentContacts { get; set; } = new();
}
