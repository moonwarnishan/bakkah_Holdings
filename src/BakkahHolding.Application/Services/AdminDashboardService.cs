using Microsoft.EntityFrameworkCore;
using BakkahHolding.Application.Interfaces;

namespace BakkahHolding.Application.Services;

public class AdminDashboardService : IAdminDashboardService
{
    private readonly IUnitOfWork _unitOfWork;

    public AdminDashboardService(IUnitOfWork unitOfWork)
    {
        _unitOfWork = unitOfWork;
    }

    public async Task<AdminDashboardStats> GetDashboardStatsAsync()
    {
        return new AdminDashboardStats
        {
            TotalProperties = await _unitOfWork.Properties.CountAsync(),
            ActiveProperties = await _unitOfWork.Properties.CountAsync(p => p.IsActive),
            FeaturedProperties = await _unitOfWork.Properties.CountAsync(p => p.IsFeatured),
            TotalAgents = await _unitOfWork.Agents.CountAsync(),
            TotalContacts = await _unitOfWork.Contacts.CountAsync(),
            UnreadContacts = await _unitOfWork.Contacts.CountAsync(c => !c.IsRead),
            TotalBlogs = await _unitOfWork.Blogs.CountAsync(),
            PublishedBlogs = await _unitOfWork.Blogs.CountAsync(b => b.IsPublished),
            TotalNewsletterSubscribers = await _unitOfWork.NewsletterSubscribers.CountAsync(n => n.IsActive),
            TotalProjects = await _unitOfWork.Projects.CountAsync(),
            TotalTestimonials = await _unitOfWork.Testimonials.CountAsync(),
            RecentProperties = await _unitOfWork.Properties.Query()
                .Include(p => p.PropertyType)
                .Include(p => p.Agent)
                .OrderByDescending(p => p.Id)
                .Take(5)
                .ToListAsync(),
            RecentContacts = await _unitOfWork.Contacts.Query()
                .OrderByDescending(c => c.Id)
                .Take(5)
                .ToListAsync()
        };
    }
}
