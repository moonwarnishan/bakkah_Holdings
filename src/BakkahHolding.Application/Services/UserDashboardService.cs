using Microsoft.EntityFrameworkCore;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Entities;

namespace BakkahHolding.Application.Services;

public class UserDashboardService : IUserDashboardService
{
    private readonly IUnitOfWork _unitOfWork;

    public UserDashboardService(IUnitOfWork unitOfWork)
    {
        _unitOfWork = unitOfWork;
    }

    public async Task<UserDashboardOverview> GetDashboardOverviewAsync()
    {
        var featuredProperties = await _unitOfWork.Properties.Query()
            .Include(p => p.PropertyType)
            .Where(p => p.IsActive && p.IsFeatured)
            .OrderByDescending(p => p.Id)
            .Take(6)
            .ToListAsync();

        var recentBlogs = await _unitOfWork.Blogs.Query()
            .Include(b => b.BlogCategory)
            .Where(b => b.IsPublished)
            .OrderByDescending(b => b.PublishedAt)
            .Take(3)
            .ToListAsync();

        return new UserDashboardOverview { FeaturedProperties = featuredProperties, RecentBlogs = recentBlogs };
    }

    public async Task<List<Property>> GetSavedPropertiesAsync(string userId)
    {
        return await _unitOfWork.FavoriteProperties.Query()
            .Where(f => f.UserId == userId)
            .Include(f => f.Property)
                .ThenInclude(p => p!.PropertyType)
            .Include(f => f.Property)
                .ThenInclude(p => p!.Agent)
            .Where(f => f.Property != null && f.Property.IsActive)
            .OrderByDescending(f => f.CreatedAt)
            .Select(f => f.Property!)
            .ToListAsync();
    }

    public async Task<UserDashboardCounts> GetCountsAsync(string userId, int? agentProfileId)
    {
        var counts = new UserDashboardCounts
        {
            SavedProperties = await _unitOfWork.FavoriteProperties.Query()
                .CountAsync(f => f.UserId == userId && f.Property != null && f.Property.IsActive),
            UnreadMessages = await _unitOfWork.Messages.Query().CountAsync(m => m.ReceiverId == userId && !m.IsRead),
            TotalMessages = await _unitOfWork.Messages.Query().CountAsync(m => m.ReceiverId == userId || m.SenderId == userId)
        };

        var mine = _unitOfWork.Properties.Query().Where(p => p.CreatedByUserId == userId
            || (agentProfileId != null && p.AgentId == agentProfileId));
        counts.MyListings = await mine.CountAsync();
        counts.PendingListings = await mine.CountAsync(p => !p.IsActive);
        return counts;
    }
}
