using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Entities;

namespace BakkahHolding.Application.Services;

public class EmailTemplateService : IEmailTemplateService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly ILogger<EmailTemplateService> _logger;

    public EmailTemplateService(IUnitOfWork unitOfWork, ILogger<EmailTemplateService> logger)
    {
        _unitOfWork = unitOfWork;
        _logger = logger;
    }

    public async Task<IEnumerable<EmailTemplate>> GetAllOrderedByNameAsync()
    {
        return await _unitOfWork.EmailTemplates.Query()
            .OrderBy(t => t.Name)
            .ToListAsync();
    }

    public async Task<EmailTemplate?> GetByIdAsync(int id)
    {
        return await _unitOfWork.EmailTemplates.GetByIdAsync(id);
    }

    public async Task CreateAsync(EmailTemplate model, string? actor)
    {
        model.CreatedAt = DateTime.UtcNow;
        await _unitOfWork.EmailTemplates.AddAsync(model);
        await _unitOfWork.SaveChangesAsync();
        _logger.LogInformation("Email template '{Name}' created by {User}", model.Name, actor);
    }

    public async Task<bool> UpdateAsync(int id, EmailTemplate model, string? actor)
    {
        var template = await _unitOfWork.EmailTemplates.GetByIdAsync(id);
        if (template == null)
        {
            return false;
        }

        template.Name = model.Name;
        template.Subject = model.Subject;
        template.SubjectBn = model.SubjectBn;
        template.BodyBn = model.BodyBn;
        template.Body = model.Body;
        template.IsActive = model.IsActive;

        await _unitOfWork.EmailTemplates.UpdateAsync(template);
        await _unitOfWork.SaveChangesAsync();
        _logger.LogInformation("Email template '{Name}' updated by {User}", model.Name, actor);
        return true;
    }

    // The original controller hard-deleted email templates directly via the DbContext.
    // Every other entity in this codebase (including EmailTemplate's own IsDeleted global
    // query filter) uses soft delete, so this brings Delete in line with that convention.
    public async Task<bool> DeleteAsync(int id, string? actor)
    {
        var template = await _unitOfWork.EmailTemplates.GetByIdAsync(id);
        if (template == null)
        {
            return false;
        }

        template.IsDeleted = true;
        template.DeletedAt = DateTime.UtcNow;
        template.DeletedBy = actor;
        await _unitOfWork.EmailTemplates.UpdateAsync(template);
        await _unitOfWork.SaveChangesAsync();
        _logger.LogInformation("Email template '{Name}' deleted by {User}", template.Name, actor);
        return true;
    }
}
