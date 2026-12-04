using Microsoft.AspNetCore.Http;
using BakkahHolding.Domain.Entities;

namespace BakkahHolding.Application.Interfaces;

public interface IFeaturedAreaService
{
    Task<IEnumerable<FeaturedArea>> GetAllOrderedAsync();
    Task<FeaturedArea?> GetByIdAsync(int id);
    Task CreateAsync(FeaturedArea model, IFormFile? image);
    Task<bool> UpdateAsync(int id, FeaturedArea model, IFormFile? image);
    Task<bool> DeleteAsync(int id, string? deletedBy);
}
