using BakkahHolding.Domain.Entities;

namespace BakkahHolding.Application.Interfaces;

public interface IPromotionService
{
    Task<(IEnumerable<Promotion> Items, int TotalItems, int TotalPromotions, int ActivePromotions, int ExpiredPromotions)> GetAdminPromotionsAsync(string? search, int page, int pageSize);
    Task<Promotion?> GetByIdAsync(int id);
    Task CreateAsync(Promotion model, string? actor);
    Task<bool> UpdateAsync(int id, Promotion model, string? actor);
    Task<bool> DeleteAsync(int id, string? actor);
    Task<Promotion?> ToggleStatusAsync(int id);
}
