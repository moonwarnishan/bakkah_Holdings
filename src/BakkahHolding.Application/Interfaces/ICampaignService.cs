using BakkahHolding.Domain.Entities;

namespace BakkahHolding.Application.Interfaces;

public interface ICampaignService
{
    Task<(IEnumerable<Campaign> Items, int TotalItems, int TotalCampaigns, int ActiveCampaigns, int ScheduledCampaigns)> GetAdminCampaignsAsync(string? search, int page, int pageSize);
    Task<Campaign?> GetByIdAsync(int id);
    Task CreateAsync(Campaign model, string? actor);
    Task<bool> UpdateAsync(int id, Campaign model, string? actor);
    Task<bool> DeleteAsync(int id, string? actor);
    Task<Campaign?> ToggleStatusAsync(int id);
}
