using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Entities;

namespace BakkahHolding.Application.Services;

public class TestimonialService : ITestimonialService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly IImageService _imageService;

    public TestimonialService(IUnitOfWork unitOfWork, IImageService imageService)
    {
        _unitOfWork = unitOfWork;
        _imageService = imageService;
    }

    public async Task<IEnumerable<Testimonial>> GetAllTestimonialsAsync()
    {
        return await _unitOfWork.Testimonials.Query()
            .OrderByDescending(t => t.CreatedAt)
            .ToListAsync();
    }

    public async Task<IEnumerable<Testimonial>> GetActiveTestimonialsAsync(int count = 5)
    {
        return await _unitOfWork.Testimonials.Query().AsNoTracking()
            .Where(t => t.IsActive)
            .OrderByDescending(t => t.CreatedAt)
            .Take(count)
            .ToListAsync();
    }

    // Admin: Testimonial CRUD

    public async Task<(IEnumerable<Testimonial> Testimonials, int TotalItems)> GetTestimonialsPagedAsync(int page, int pageSize)
    {
        var query = _unitOfWork.Testimonials.Query().AsQueryable();

        var totalItems = await query.CountAsync();

        var testimonials = await query
            .OrderByDescending(t => t.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        return (testimonials, totalItems);
    }

    public async Task<Testimonial?> GetTestimonialByIdAsync(int id)
    {
        return await _unitOfWork.Testimonials.GetByIdAsync(id);
    }

    public async Task<Testimonial> CreateTestimonialAsync(Testimonial testimonial, IFormFile? photo)
    {
        if (photo != null)
        {
            testimonial.Photo = await SaveImageAsync(photo, "testimonials");
        }

        await _unitOfWork.Testimonials.AddAsync(testimonial);
        await _unitOfWork.SaveChangesAsync();
        return testimonial;
    }

    public async Task<bool> UpdateTestimonialAsync(Testimonial testimonial, IFormFile? photo)
    {
        var existing = await _unitOfWork.Testimonials.GetByIdAsync(testimonial.Id);
        if (existing == null)
        {
            return false;
        }

        existing.Name = testimonial.Name;
        existing.Position = testimonial.Position;
        existing.PositionBn = testimonial.PositionBn;
        existing.ContentBn = testimonial.ContentBn;
        existing.Company = testimonial.Company;
        existing.Content = testimonial.Content;
        existing.Rating = testimonial.Rating;
        existing.IsActive = testimonial.IsActive;

        if (photo != null)
        {
            existing.Photo = await SaveImageAsync(photo, "testimonials");
        }

        await _unitOfWork.Testimonials.UpdateAsync(existing);
        await _unitOfWork.SaveChangesAsync();
        return true;
    }

    public async Task<bool> DeleteTestimonialAsync(int id, string? deletedBy)
    {
        var testimonial = await _unitOfWork.Testimonials.GetByIdAsync(id);
        if (testimonial == null)
        {
            return false;
        }

        // Soft delete instead of hard delete
        testimonial.IsDeleted = true;
        testimonial.DeletedAt = DateTime.UtcNow;
        testimonial.DeletedBy = deletedBy;
        await _unitOfWork.Testimonials.UpdateAsync(testimonial);
        await _unitOfWork.SaveChangesAsync();
        return true;
    }

    private async Task<string> SaveImageAsync(IFormFile file, string folder)
    {
        var result = await _imageService.UploadAndConvertToWebPAsync(file, folder, new ImageOptions { MaxWidth = 600, MaxHeight = 600, Quality = 85 });
        return result.Success ? result.ImagePath! : string.Empty;
    }
}
