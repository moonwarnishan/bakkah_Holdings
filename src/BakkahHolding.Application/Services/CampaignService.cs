using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Entities;

namespace BakkahHolding.Application.Services;

public class CampaignService : ICampaignService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly ILogger<CampaignService> _logger;

    public CampaignService(IUnitOfWork unitOfWork, ILogger<CampaignService> logger)
    {
        _unitOfWork = unitOfWork;
        _logger = logger;
    }

    public async Task<(IEnumerable<Campaign> Items, int TotalItems, int TotalCampaigns, int ActiveCampaigns, int ScheduledCampaigns)> GetAdminCampaignsAsync(string? search, int page, int pageSize)
    {
        var now = DateTime.UtcNow;
        var query = _unitOfWork.Campaigns.Query();

        if (!string.IsNullOrWhiteSpace(search))
        {
            query = query.Where(c => c.Name.Contains(search));
        }

        var totalCampaigns = await query.CountAsync();
        var activeCampaigns = await query.CountAsync(c => c.IsActive && c.StartDate <= now && c.EndDate >= now);
        var scheduledCampaigns = await query.CountAsync(c => c.IsActive && c.StartDate > now);

        var totalItems = await query.CountAsync();

        var items = await query
            .OrderByDescending(c => c.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        return (items, totalItems, totalCampaigns, activeCampaigns, scheduledCampaigns);
    }

    public async Task<Campaign?> GetByIdAsync(int id)
    {
        return await _unitOfWork.Campaigns.GetByIdAsync(id);
    }

    public async Task CreateAsync(Campaign model, string? actor)
    {
        model.CreatedAt = DateTime.UtcNow;
        await _unitOfWork.Campaigns.AddAsync(model);
        await _unitOfWork.SaveChangesAsync();
        _logger.LogInformation("Campaign '{Name}' created by {User}", model.Name, actor);
    }

    public async Task<bool> UpdateAsync(int id, Campaign model, string? actor)
    {
        var campaign = await _unitOfWork.Campaigns.GetByIdAsync(id);
        if (campaign == null)
        {
            return false;
        }

        campaign.Name = model.Name;
        campaign.NameBn = model.NameBn;
        campaign.Description = model.Description;
        campaign.DescriptionBn = model.DescriptionBn;
        campaign.Type = model.Type;
        campaign.StartDate = model.StartDate;
        campaign.EndDate = model.EndDate;
        campaign.IsActive = model.IsActive;

        await _unitOfWork.Campaigns.UpdateAsync(campaign);
        await _unitOfWork.SaveChangesAsync();
        _logger.LogInformation("Campaign '{Name}' updated by {User}", model.Name, actor);
        return true;
    }

    public async Task<bool> DeleteAsync(int id, string? actor)
    {
        var campaign = await _unitOfWork.Campaigns.GetByIdAsync(id);
        if (campaign == null)
        {
            return false;
        }

        campaign.IsDeleted = true;
        campaign.DeletedAt = DateTime.UtcNow;
        campaign.DeletedBy = actor ?? "Admin";
        await _unitOfWork.Campaigns.UpdateAsync(campaign);
        await _unitOfWork.SaveChangesAsync();
        _logger.LogInformation("Campaign '{Name}' deleted by {User}", campaign.Name, actor);
        return true;
    }

    public async Task<Campaign?> ToggleStatusAsync(int id)
    {
        var campaign = await _unitOfWork.Campaigns.GetByIdAsync(id);
        if (campaign == null)
        {
            return null;
        }

        campaign.IsActive = !campaign.IsActive;
        await _unitOfWork.Campaigns.UpdateAsync(campaign);
        await _unitOfWork.SaveChangesAsync();
        return campaign;
    }
}
