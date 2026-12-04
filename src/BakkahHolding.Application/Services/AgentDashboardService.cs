using Microsoft.EntityFrameworkCore;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Entities;

namespace BakkahHolding.Application.Services;

public class AgentDashboardService : IAgentDashboardService
{
    private readonly IUnitOfWork _unitOfWork;

    public AgentDashboardService(IUnitOfWork unitOfWork)
    {
        _unitOfWork = unitOfWork;
    }

    public async Task<(Agent Agent, bool WasCreated)> GetOrCreateAgentProfileAsync(string? firstName, string? lastName, string? email, string? phone)
    {
        var agent = await _unitOfWork.Agents.FirstOrDefaultAsync(a => a.Email == email);

        if (agent != null)
        {
            return (agent, false);
        }

        agent = new Agent
        {
            Name = $"{firstName} {lastName}".Trim(),
            Email = email ?? "",
            Phone = phone ?? "",
            Slug = GenerateSlug($"{firstName} {lastName}"),
            IsActive = true
        };

        await _unitOfWork.Agents.AddAsync(agent);
        await _unitOfWork.SaveChangesAsync();

        return (agent, true);
    }

    public async Task<AgentDashboardStats> GetDashboardStatsAsync(int agentId)
    {
        return new AgentDashboardStats
        {
            TotalProperties = await _unitOfWork.Properties.CountAsync(p => p.AgentId == agentId),
            ActiveProperties = await _unitOfWork.Properties.CountAsync(p => p.AgentId == agentId && p.IsActive),
            FeaturedProperties = await _unitOfWork.Properties.CountAsync(p => p.AgentId == agentId && p.IsFeatured),
            TotalInquiries = await _unitOfWork.Contacts.CountAsync(c => c.AgentId == agentId),
            UnreadInquiries = await _unitOfWork.Contacts.CountAsync(c => c.AgentId == agentId && !c.IsRead),
            RecentProperties = await _unitOfWork.Properties.Query()
                .Include(p => p.PropertyType)
                .Include(p => p.PropertyCategory)
                .Where(p => p.AgentId == agentId)
                .OrderByDescending(p => p.Id)
                .Take(5)
                .ToListAsync(),
            RecentInquiries = await _unitOfWork.Contacts.Query()
                .Where(c => c.AgentId == agentId)
                .OrderByDescending(c => c.Id)
                .Take(5)
                .ToListAsync()
        };
    }

    private static string GenerateSlug(string name)
    {
        var slug = name.ToLower()
            .Replace(" ", "-")
            .Replace("'", "")
            .Replace("\"", "");
        return System.Text.RegularExpressions.Regex.Replace(slug, @"[^a-z0-9\-]", "");
    }
}
