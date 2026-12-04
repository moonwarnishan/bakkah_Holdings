using Microsoft.AspNetCore.Http;
using BakkahHolding.Domain.Entities;

namespace BakkahHolding.Application.Interfaces;

public interface IProjectService
{
    Task<IEnumerable<Project>> GetAllProjectsAsync();
    Task<IEnumerable<Project>> GetFeaturedProjectsAsync(int count = 3);
    Task<Project?> GetProjectByIdAsync(int id);
    Task<Project?> GetProjectBySlugAsync(string slug);

    // Admin CRUD
    Task<(IEnumerable<Project> Items, int TotalItems)> GetAdminProjectsAsync(string? search, int page, int pageSize);
    Task CreateAsync(Project project, IFormFile? featuredImage);
    Task<bool> UpdateAsync(int id, Project project, IFormFile? featuredImage);
    Task<bool> DeleteAsync(int id, string? deletedBy);
}
