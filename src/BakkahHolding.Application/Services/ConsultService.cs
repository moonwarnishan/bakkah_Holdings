using Microsoft.EntityFrameworkCore;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Entities;

namespace BakkahHolding.Application.Services;

public class ConsultService : IConsultService
{
    private readonly IUnitOfWork _unitOfWork;

    public ConsultService(IUnitOfWork unitOfWork)
    {
        _unitOfWork = unitOfWork;
    }

    public async Task<Consult> SubmitConsultAsync(Consult consult)
    {
        if (string.IsNullOrWhiteSpace(consult.Name))
            throw new ArgumentException("Name is required.", nameof(consult));
        if (string.IsNullOrWhiteSpace(consult.Email))
            throw new ArgumentException("Email is required.", nameof(consult));

        consult.Status = ConsultStatus.Unread;
        consult.CreatedAt = DateTime.UtcNow;
        await _unitOfWork.Consults.AddAsync(consult);
        await _unitOfWork.SaveChangesAsync();
        return consult;
    }

    public async Task<IEnumerable<Consult>> GetAllConsultsAsync()
    {
        return await _unitOfWork.Consults.Query()
            .Include(c => c.Property)
            .Include(c => c.Project)
            .OrderByDescending(c => c.CreatedAt)
            .ToListAsync();
    }

    public async Task<Consult?> GetConsultByIdAsync(int id)
    {
        return await _unitOfWork.Consults.Query()
            .Include(c => c.Property)
            .Include(c => c.Project)
            .FirstOrDefaultAsync(c => c.Id == id);
    }

    public async Task MarkAsReadAsync(int id)
    {
        var consult = await _unitOfWork.Consults.GetByIdAsync(id);
        if (consult != null)
        {
            consult.Status = ConsultStatus.Read;
            consult.UpdatedAt = DateTime.UtcNow;
            await _unitOfWork.Consults.UpdateAsync(consult);
            await _unitOfWork.SaveChangesAsync();
        }
    }

    public async Task MarkAsRepliedAsync(int id)
    {
        var consult = await _unitOfWork.Consults.GetByIdAsync(id);
        if (consult != null)
        {
            consult.Status = ConsultStatus.Replied;
            consult.UpdatedAt = DateTime.UtcNow;
            await _unitOfWork.Consults.UpdateAsync(consult);
            await _unitOfWork.SaveChangesAsync();
        }
    }

    // Admin: Consult CRUD

    public async Task<(IEnumerable<Consult> Consults, int TotalItems)> GetConsultsPagedAsync(ConsultStatus? status, int page, int pageSize)
    {
        var query = _unitOfWork.Consults.Query()
            .Include(c => c.Property)
            .Include(c => c.Project)
            .AsQueryable();

        if (status.HasValue)
        {
            query = query.Where(c => c.Status == status);
        }

        var totalItems = await query.CountAsync();

        var consults = await query
            .OrderByDescending(c => c.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        return (consults, totalItems);
    }

    public async Task<int> GetUnreadCountAsync()
    {
        return await _unitOfWork.Consults.CountAsync(c => c.Status == ConsultStatus.Unread);
    }

    public async Task<Consult?> GetConsultDetailsAndMarkReadAsync(int id)
    {
        var consult = await _unitOfWork.Consults.Query()
            .Include(c => c.Property)
            .Include(c => c.Project)
            .FirstOrDefaultAsync(c => c.Id == id);

        if (consult == null)
        {
            return null;
        }

        if (consult.Status == ConsultStatus.Unread)
        {
            consult.Status = ConsultStatus.Read;
            await _unitOfWork.Consults.UpdateAsync(consult);
            await _unitOfWork.SaveChangesAsync();
        }

        return consult;
    }

    public async Task<bool> DeleteConsultAsync(int id, string? deletedBy)
    {
        var consult = await _unitOfWork.Consults.GetByIdAsync(id);
        if (consult == null)
        {
            return false;
        }

        consult.IsDeleted = true;
        consult.DeletedAt = DateTime.UtcNow;
        consult.DeletedBy = deletedBy;
        await _unitOfWork.Consults.UpdateAsync(consult);
        await _unitOfWork.SaveChangesAsync();
        return true;
    }
}
