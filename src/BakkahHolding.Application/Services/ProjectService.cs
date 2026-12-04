using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Entities;

namespace BakkahHolding.Application.Services;

public class ProjectService : IProjectService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly ISlugService _slugService;
    private readonly IImageService _imageService;

    public ProjectService(IUnitOfWork unitOfWork, ISlugService slugService, IImageService imageService)
    {
        _unitOfWork = unitOfWork;
        _slugService = slugService;
        _imageService = imageService;
    }

    public async Task<IEnumerable<Project>> GetAllProjectsAsync()
    {
        return await _unitOfWork.Projects.Query().AsNoTracking()
            .Where(p => p.IsActive)
            .OrderByDescending(p => p.CreatedAt)
            .ToListAsync();
    }

    public async Task<IEnumerable<Project>> GetFeaturedProjectsAsync(int count = 3)
    {
        return await _unitOfWork.Projects.Query().AsNoTracking()
            .Where(p => p.IsActive && p.IsFeatured)
            .OrderByDescending(p => p.CreatedAt)
            .Take(count)
            .ToListAsync();
    }

    public async Task<Project?> GetProjectByIdAsync(int id)
    {
        return await _unitOfWork.Projects.GetByIdAsync(id);
    }

    public async Task<Project?> GetProjectBySlugAsync(string slug)
    {
        return await _unitOfWork.Projects.FirstOrDefaultAsync(p => p.Slug == slug);
    }

    public async Task<(IEnumerable<Project> Items, int TotalItems)> GetAdminProjectsAsync(string? search, int page, int pageSize)
    {
        var query = _unitOfWork.Projects.Query();

        if (!string.IsNullOrWhiteSpace(search))
        {
            query = query.Where(p => p.Title.Contains(search));
        }

        var totalItems = await query.CountAsync();

        var items = await query
            .OrderByDescending(p => p.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        return (items, totalItems);
    }

    public async Task CreateAsync(Project project, IFormFile? featuredImage)
    {
        project.Slug = await _slugService.GenerateUniqueAsync(project.Title,
            candidate => _unitOfWork.Projects.Query().IgnoreQueryFilters().AnyAsync(p => p.Slug == candidate),
            fallback: "project");

        if (featuredImage != null)
        {
            project.FeaturedImage = await SaveImageAsync(featuredImage);
        }

        await _unitOfWork.Projects.AddAsync(project);
        await _unitOfWork.SaveChangesAsync();
    }

    public async Task<bool> UpdateAsync(int id, Project project, IFormFile? featuredImage)
    {
        var existingProject = await _unitOfWork.Projects.GetByIdAsync(id);
        if (existingProject == null)
        {
            return false;
        }

        existingProject.Title = project.Title;
        existingProject.Slug = await _slugService.GenerateUniqueAsync(project.Title,
            candidate => _unitOfWork.Projects.Query().IgnoreQueryFilters().AnyAsync(p => p.Slug == candidate && p.Id != id),
            fallback: "project");
        existingProject.Description = project.Description;
        existingProject.TitleBn = project.TitleBn;
        existingProject.DescriptionBn = project.DescriptionBn;
        existingProject.Location = project.Location;
        existingProject.Status = project.Status;
        existingProject.CompletionDate = project.CompletionDate;
        existingProject.TotalUnits = project.TotalUnits;
        existingProject.IsFeatured = project.IsFeatured;
        existingProject.IsActive = project.IsActive;

        if (featuredImage != null)
        {
            existingProject.FeaturedImage = await SaveImageAsync(featuredImage);
        }

        await _unitOfWork.Projects.UpdateAsync(existingProject);
        await _unitOfWork.SaveChangesAsync();
        return true;
    }

    public async Task<bool> DeleteAsync(int id, string? deletedBy)
    {
        var project = await _unitOfWork.Projects.GetByIdAsync(id);
        if (project == null)
        {
            return false;
        }

        project.IsDeleted = true;
        project.DeletedAt = DateTime.UtcNow;
        project.DeletedBy = deletedBy;
        await _unitOfWork.Projects.UpdateAsync(project);
        await _unitOfWork.SaveChangesAsync();
        return true;
    }

    private async Task<string> SaveImageAsync(IFormFile file)
    {
        var result = await _imageService.UploadAndConvertToWebPAsync(file, "projects", new ImageOptions { MaxWidth = 1200, Quality = 85 });
        return result.Success ? result.ImagePath! : string.Empty;
    }
}
