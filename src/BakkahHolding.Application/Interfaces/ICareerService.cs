using BakkahHolding.Domain.Entities;

namespace BakkahHolding.Application.Interfaces;

public interface ICareerService
{
    Task<IEnumerable<Career>> GetAllCareersAsync();
    Task<IEnumerable<Career>> GetActiveCareersAsync();
    Task<Career?> GetCareerByIdAsync(int id);

    // Admin: Career CRUD
    Task<(IEnumerable<Career> Careers, int TotalItems)> GetCareersPagedAsync(string? search, int page, int pageSize);
    Task<Dictionary<int, int>> GetApplicationCountsAsync(IEnumerable<int> careerIds);
    Task<Career> CreateCareerAsync(Career career);
    Task<bool> UpdateCareerAsync(Career career);
    Task<bool> DeleteCareerAsync(int id, string? deletedBy);
    Task ToggleCareerStatusAsync(int id);

    // Admin: Job applications
    Task<IEnumerable<JobApplication>> GetApplicationsByCareerAsync(int careerId);
    Task<JobApplication?> GetApplicationDetailAsync(int id);
    Task<bool> UpdateApplicationStatusAsync(int id, string status, string? adminNotes);

    // Public job-application flow
    Task<bool> HasAppliedAsync(int careerId, string email);
    Task<JobApplication> SubmitApplicationAsync(JobApplication application);
}
