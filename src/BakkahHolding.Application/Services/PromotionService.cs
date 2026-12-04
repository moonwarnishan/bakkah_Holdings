using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Entities;

namespace BakkahHolding.Application.Services;

public class PromotionService : IPromotionService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly ILogger<PromotionService> _logger;

    public PromotionService(IUnitOfWork unitOfWork, ILogger<PromotionService> logger)
    {
        _unitOfWork = unitOfWork;
        _logger = logger;
    }

    public async Task<(IEnumerable<Promotion> Items, int TotalItems, int TotalPromotions, int ActivePromotions, int ExpiredPromotions)> GetAdminPromotionsAsync(string? search, int page, int pageSize)
    {
        var now = DateTime.UtcNow;
        var query = _unitOfWork.Promotions.Query();

        if (!string.IsNullOrWhiteSpace(search))
        {
            query = query.Where(p => p.Title.Contains(search) || (p.Code != null && p.Code.Contains(search)));
        }

        var totalPromotions = await query.CountAsync();
        var activePromotions = await query.CountAsync(p => p.IsActive && p.StartDate <= now && p.EndDate >= now);
        var expiredPromotions = await query.CountAsync(p => p.EndDate < now);

        var totalItems = await query.CountAsync();

        var items = await query
            .OrderByDescending(p => p.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        return (items, totalItems, totalPromotions, activePromotions, expiredPromotions);
    }

    public async Task<Promotion?> GetByIdAsync(int id)
    {
        return await _unitOfWork.Promotions.GetByIdAsync(id);
    }

    public async Task CreateAsync(Promotion model, string? actor)
    {
        model.CreatedAt = DateTime.UtcNow;
        await _unitOfWork.Promotions.AddAsync(model);
        await _unitOfWork.SaveChangesAsync();
        _logger.LogInformation("Promotion '{Title}' created by {User}", model.Title, actor);
    }

    public async Task<bool> UpdateAsync(int id, Promotion model, string? actor)
    {
        var promotion = await _unitOfWork.Promotions.GetByIdAsync(id);
        if (promotion == null)
        {
            return false;
        }

        promotion.Title = model.Title;
        promotion.TitleBn = model.TitleBn;
        promotion.Description = model.Description;
        promotion.DescriptionBn = model.DescriptionBn;
        promotion.DiscountType = model.DiscountType;
        promotion.DiscountValue = model.DiscountValue;
        promotion.Code = model.Code;
        promotion.StartDate = model.StartDate;
        promotion.EndDate = model.EndDate;
        promotion.IsActive = model.IsActive;

        await _unitOfWork.Promotions.UpdateAsync(promotion);
        await _unitOfWork.SaveChangesAsync();
        _logger.LogInformation("Promotion '{Title}' updated by {User}", model.Title, actor);
        return true;
    }

    public async Task<bool> DeleteAsync(int id, string? actor)
    {
        var promotion = await _unitOfWork.Promotions.GetByIdAsync(id);
        if (promotion == null)
        {
            return false;
        }

        promotion.IsDeleted = true;
        promotion.DeletedAt = DateTime.UtcNow;
        promotion.DeletedBy = actor ?? "Admin";
        await _unitOfWork.Promotions.UpdateAsync(promotion);
        await _unitOfWork.SaveChangesAsync();
        _logger.LogInformation("Promotion '{Title}' deleted by {User}", promotion.Title, actor);
        return true;
    }

    public async Task<Promotion?> ToggleStatusAsync(int id)
    {
        var promotion = await _unitOfWork.Promotions.GetByIdAsync(id);
        if (promotion == null)
        {
            return null;
        }

        promotion.IsActive = !promotion.IsActive;
        await _unitOfWork.Promotions.UpdateAsync(promotion);
        await _unitOfWork.SaveChangesAsync();
        return promotion;
    }
}
