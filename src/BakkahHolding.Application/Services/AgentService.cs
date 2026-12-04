using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Entities;

namespace BakkahHolding.Application.Services;

public class AgentService : IAgentService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly ISlugService _slugService;
    private readonly IImageService _imageService;
    private readonly IAgentRoleLookup _agentRoles;

    public AgentService(IUnitOfWork unitOfWork, ISlugService slugService, IImageService imageService, IAgentRoleLookup agentRoles)
    {
        _unitOfWork = unitOfWork;
        _slugService = slugService;
        _imageService = imageService;
        _agentRoles = agentRoles;
    }

    // Internal/admin placeholder profiles (e.g. "Admin User") are real Agent rows that
    // shouldn't surface on any public page regardless of their Active flag — filtered by
    // name here rather than relying on someone remembering to flip Active on every one.
    // Also hides specific internal/test people by name, e-mail or phone, and property-owner
    // profiles whose account is not an Agent - see PublicAgentFilter.
    private async Task<Func<Agent, bool>> VisibilityAsync()
    {
        var agentEmails = await _agentRoles.GetAgentRoleEmailsAsync();
        return a => BakkahHolding.Application.Common.PublicAgentFilter.IsPubliclyVisible(a, agentEmails);
    }

    public async Task<bool> IsPubliclyVisibleAsync(Agent agent) => (await VisibilityAsync())(agent);

    public async Task<IEnumerable<Agent>> GetAllAgentsAsync()
    {
        var agents = await _unitOfWork.Agents.Query().AsNoTracking()
            .Where(a => a.IsActive)
            .OrderBy(a => a.Name)
            .ToListAsync();

        var isVisible = await VisibilityAsync();
        var visible = agents.Where(isVisible).ToList();
        await FillListingCountsAsync(visible);
        return visible;
    }

    public async Task<IEnumerable<Agent>> GetTopAgentsByListingsAsync(int count)
    {
        if (count < 1) count = 1;

        // Fetch a wider ordered window, then drop hidden profiles, so hiding someone never leaves
        // the home page short of agents.
        var agents = await _unitOfWork.Agents.Query()
            .AsNoTracking()
            .Where(a => a.IsActive)
            .OrderByDescending(a => a.Properties.Count(p => p.IsActive && !p.IsDeleted))
            .ThenBy(a => a.Name)
            .Take(count + 20)
            .ToListAsync();

        var isVisible = await VisibilityAsync();
        var top = agents.Where(isVisible).Take(count).ToList();
        await FillListingCountsAsync(top);
        return top;
    }

    public async Task<IEnumerable<Agent>> GetFeaturedAgentsAsync(int count = 4)
    {
        var featured = await _unitOfWork.Agents.Query().AsNoTracking()
            .Where(a => a.IsActive && a.IsFeatured)
            .OrderBy(a => a.Name)
            .ToListAsync();

        var isVisible = await VisibilityAsync();
        featured = featured.Where(isVisible).Take(count).ToList();

        if (featured.Any())
        {
            await FillListingCountsAsync(featured);
            return featured;
        }

        var fallback = await _unitOfWork.Agents.Query().AsNoTracking()
            .Where(a => a.IsActive)
            .OrderBy(a => a.Name)
            .ToListAsync();

        var fallbackVisible = fallback.Where(isVisible).Take(count).ToList();
        await FillListingCountsAsync(fallbackVisible);
        return fallbackVisible;
    }

    public async Task<Agent?> GetAgentByIdAsync(int id)
    {
        var agent = await _unitOfWork.Agents.Query().AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == id);

        if (agent == null || !await IsPubliclyVisibleAsync(agent)) return null;
        await FillListingCountsAsync(new List<Agent> { agent });
        return agent;
    }

    public async Task<Agent?> GetAgentBySlugAsync(string slug)
    {
        var agent = await _unitOfWork.Agents.Query().AsNoTracking()
            .FirstOrDefaultAsync(a => a.Slug == slug);

        if (agent == null || !await IsPubliclyVisibleAsync(agent)) return null;
        await FillListingCountsAsync(new List<Agent> { agent });
        return agent;
    }

    /// <summary>
    /// Active-listing count per agent with one grouped COUNT query. Public pages only show the
    /// number, so loading every listing (with descriptions) per agent was wasted work.
    /// </summary>
    private async Task FillListingCountsAsync(List<Agent> agents)
    {
        if (agents.Count == 0) return;
        var ids = agents.Select(a => a.Id).ToList();
        var counts = await _unitOfWork.Properties.Query().AsNoTracking()
            .Where(p => p.IsActive && p.AgentId != null && ids.Contains(p.AgentId.Value))
            .GroupBy(p => p.AgentId!.Value)
            .Select(g => new { AgentId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.AgentId, x => x.Count);

        foreach (var a in agents)
            a.ActiveListingCount = counts.TryGetValue(a.Id, out var n) ? n : 0;
    }

    public async Task<int> GetAgentCountAsync()
    {
        var agents = await _unitOfWork.Agents.Query()
            .Where(a => a.IsActive)
            .Select(a => new { a.Name, a.Email, a.Phone, a.WhatsApp, a.Bio })
            .ToListAsync();

        var agentEmails = await _agentRoles.GetAgentRoleEmailsAsync();
        return agents.Count(a => !BakkahHolding.Application.Common.PublicAgentFilter.IsOwnerOnly(a.Bio, a.Email, agentEmails)
            && BakkahHolding.Application.Common.PublicAgentFilter.IsPubliclyVisible(a.Name, a.Email, a.Phone, a.WhatsApp));
    }

    public async Task<(IEnumerable<Agent> Items, int TotalItems)> GetAdminAgentsAsync(string? search, int page, int pageSize)
    {
        var query = _unitOfWork.Agents.Query();

        if (!string.IsNullOrWhiteSpace(search))
        {
            query = query.Where(a => a.Name.Contains(search) || (a.Email != null && a.Email.Contains(search)));
        }

        var totalItems = await query.CountAsync();

        var items = await query
            .OrderByDescending(a => a.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        return (items, totalItems);
    }

    public async Task<Agent?> GetByIdForAdminAsync(int id)
    {
        return await _unitOfWork.Agents.GetByIdAsync(id);
    }

    public async Task CreateAsync(Agent agent, IFormFile? photo)
    {
        agent.Slug = await _slugService.GenerateUniqueAsync(agent.Name,
            candidate => _unitOfWork.Agents.Query().IgnoreQueryFilters().AnyAsync(a => a.Slug == candidate),
            fallback: "agent");

        if (photo != null)
        {
            var imageResult = await _imageService.UploadAndConvertToWebPAsync(photo, "agents", new ImageOptions { MaxWidth = 600, MaxHeight = 600, Quality = 85 });
            if (imageResult.Success)
            {
                agent.Photo = imageResult.ImagePath;
            }
        }

        await _unitOfWork.Agents.AddAsync(agent);
        await _unitOfWork.SaveChangesAsync();
    }

    public async Task<bool> UpdateAsync(int id, Agent agent, IFormFile? photo)
    {
        var existingAgent = await _unitOfWork.Agents.GetByIdAsync(id);
        if (existingAgent == null)
        {
            return false;
        }

        existingAgent.Name = agent.Name;
        existingAgent.Slug = await _slugService.GenerateUniqueAsync(agent.Name,
            candidate => _unitOfWork.Agents.Query().IgnoreQueryFilters().AnyAsync(a => a.Slug == candidate && a.Id != id),
            fallback: "agent");
        existingAgent.Email = agent.Email;
        existingAgent.Phone = agent.Phone;
        existingAgent.WhatsApp = agent.WhatsApp;
        existingAgent.Address = agent.Address;
        existingAgent.Description = agent.Description;
        existingAgent.DescriptionBn = agent.DescriptionBn;
        existingAgent.Bio = agent.Bio;
        existingAgent.BioBn = agent.BioBn;
        existingAgent.FacebookUrl = agent.FacebookUrl;
        existingAgent.TwitterUrl = agent.TwitterUrl;
        existingAgent.LinkedInUrl = agent.LinkedInUrl;
        existingAgent.InstagramUrl = agent.InstagramUrl;
        existingAgent.IsFeatured = agent.IsFeatured;
        existingAgent.IsActive = agent.IsActive;

        if (photo != null)
        {
            var imageResult = await _imageService.UploadAndConvertToWebPAsync(photo, "agents", new ImageOptions { MaxWidth = 600, MaxHeight = 600, Quality = 85 });
            if (imageResult.Success)
            {
                existingAgent.Photo = imageResult.ImagePath;
            }
        }

        await _unitOfWork.Agents.UpdateAsync(existingAgent);
        await _unitOfWork.SaveChangesAsync();
        return true;
    }

    public async Task<bool> DeleteAsync(int id, string? deletedBy)
    {
        var agent = await _unitOfWork.Agents.GetByIdAsync(id);
        if (agent == null)
        {
            return false;
        }

        agent.IsDeleted = true;
        agent.DeletedAt = DateTime.UtcNow;
        agent.DeletedBy = deletedBy;
        await _unitOfWork.Agents.UpdateAsync(agent);
        await _unitOfWork.SaveChangesAsync();
        return true;
    }
}
