using Microsoft.AspNetCore.Http;
using BakkahHolding.Domain.Entities;

namespace BakkahHolding.Application.Interfaces;

public interface IAgentService
{
    Task<IEnumerable<Agent>> GetAllAgentsAsync();
    Task<IEnumerable<Agent>> GetFeaturedAgentsAsync(int count = 4);

    // Public agents with the most active listings, ordered and limited in the database
    // (the home page used GetAllAgentsAsync and sorted in memory - every agent and every
    // active property were loaded on each hit of the busiest page on the site).
    Task<IEnumerable<Agent>> GetTopAgentsByListingsAsync(int count);
    Task<Agent?> GetAgentByIdAsync(int id);
    Task<Agent?> GetAgentBySlugAsync(string slug);
    Task<int> GetAgentCountAsync();

    // Admin CRUD — unlike the public lookups above, these are NOT filtered through
    // IsPubliclyVisible, so admins can manage every agent row regardless of name.
    Task<(IEnumerable<Agent> Items, int TotalItems)> GetAdminAgentsAsync(string? search, int page, int pageSize);
    Task<Agent?> GetByIdForAdminAsync(int id);
    Task CreateAsync(Agent agent, IFormFile? photo);
    Task<bool> UpdateAsync(int id, Agent agent, IFormFile? photo);
    Task<bool> DeleteAsync(int id, string? deletedBy);
}
