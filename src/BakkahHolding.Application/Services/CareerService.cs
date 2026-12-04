using Microsoft.EntityFrameworkCore;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Entities;

namespace BakkahHolding.Application.Services;

public class CareerService : ICareerService
{
    private readonly IUnitOfWork _unitOfWork;

    public CareerService(IUnitOfWork unitOfWork)
    {
        _unitOfWork = unitOfWork;
    }

    public async Task<IEnumerable<Career>> GetAllCareersAsync()
    {
        return await _unitOfWork.Careers.GetAllAsync();
    }

    public async Task<IEnumerable<Career>> GetActiveCareersAsync()
    {
        var careers = await _unitOfWork.Careers.FindAsync(c => c.IsActive);
        return careers.OrderByDescending(c => c.CreatedAt);
    }

    public async Task<Career?> GetCareerByIdAsync(int id)
    {
        return await _unitOfWork.Careers.GetByIdAsync(id);
    }

    // Admin: Career CRUD

    public async Task<(IEnumerable<Career> Careers, int TotalItems)> GetCareersPagedAsync(string? search, int page, int pageSize)
    {
        var query = _unitOfWork.Careers.Query().AsQueryable();

        if (!string.IsNullOrWhiteSpace(search))
        {
            query = query.Where(c => c.Name.Contains(search) || (c.Location != null && c.Location.Contains(search)));
        }

        var totalItems = await query.CountAsync();

        var careers = await query
            .OrderByDescending(c => c.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        return (careers, totalItems);
    }

    public async Task<Dictionary<int, int>> GetApplicationCountsAsync(IEnumerable<int> careerIds)
    {
        return await _unitOfWork.JobApplications.Query()
            .Where(a => careerIds.Contains(a.CareerId))
            .GroupBy(a => a.CareerId)
            .Select(g => new { CareerId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.CareerId, x => x.Count);
    }

    public async Task<Career> CreateCareerAsync(Career career)
    {
        await _unitOfWork.Careers.AddAsync(career);
        await _unitOfWork.SaveChangesAsync();
        return career;
    }

    public async Task<bool> UpdateCareerAsync(Career career)
    {
        var existing = await _unitOfWork.Careers.GetByIdAsync(career.Id);
        if (existing == null)
        {
            return false;
        }

        existing.Name = career.Name;
        existing.Location = career.Location;
        existing.Salary = career.Salary;
        existing.Description = career.Description;
        existing.NameBn = career.NameBn;
        existing.DescriptionBn = career.DescriptionBn;
        existing.ContentBn = career.ContentBn;
        existing.Content = career.Content;
        existing.IsActive = career.IsActive;

        await _unitOfWork.Careers.UpdateAsync(existing);
        await _unitOfWork.SaveChangesAsync();
        return true;
    }

    public async Task<bool> DeleteCareerAsync(int id, string? deletedBy)
    {
        var career = await _unitOfWork.Careers.GetByIdAsync(id);
        if (career == null)
        {
            return false;
        }

        career.IsDeleted = true;
        career.DeletedAt = DateTime.UtcNow;
        career.DeletedBy = deletedBy;
        await _unitOfWork.Careers.UpdateAsync(career);
        await _unitOfWork.SaveChangesAsync();
        return true;
    }

    public async Task ToggleCareerStatusAsync(int id)
    {
        var career = await _unitOfWork.Careers.GetByIdAsync(id);
        if (career != null)
        {
            career.IsActive = !career.IsActive;
            await _unitOfWork.Careers.UpdateAsync(career);
            await _unitOfWork.SaveChangesAsync();
        }
    }

    // Admin: Job applications

    public async Task<IEnumerable<JobApplication>> GetApplicationsByCareerAsync(int careerId)
    {
        return await _unitOfWork.JobApplications.Query()
            .Where(a => a.CareerId == careerId)
            .OrderByDescending(a => a.CreatedAt)
            .ToListAsync();
    }

    public async Task<JobApplication?> GetApplicationDetailAsync(int id)
    {
        return await _unitOfWork.JobApplications.Query()
            .Include(a => a.Career)
            .FirstOrDefaultAsync(a => a.Id == id);
    }

    public async Task<bool> UpdateApplicationStatusAsync(int id, string status, string? adminNotes)
    {
        var application = await _unitOfWork.JobApplications.GetByIdAsync(id);
        if (application == null)
        {
            return false;
        }

        application.Status = status;
        application.AdminNotes = adminNotes;
        await _unitOfWork.JobApplications.UpdateAsync(application);
        await _unitOfWork.SaveChangesAsync();
        return true;
    }

    public async Task<bool> HasAppliedAsync(int careerId, string email)
    {
        return await _unitOfWork.JobApplications.AnyAsync(a => a.CareerId == careerId && a.Email == email);
    }

    public async Task<JobApplication> SubmitApplicationAsync(JobApplication application)
    {
        application.Status = "Pending";
        application.AdminNotes = null;   // bound from the public form: never trust admin-only fields
        await _unitOfWork.JobApplications.AddAsync(application);
        await _unitOfWork.SaveChangesAsync();
        return application;
    }
}
