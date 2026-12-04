using BakkahHolding.Domain.Entities;

namespace BakkahHolding.Application.Interfaces;

public interface IEmailTemplateService
{
    Task<IEnumerable<EmailTemplate>> GetAllOrderedByNameAsync();
    Task<EmailTemplate?> GetByIdAsync(int id);
    Task CreateAsync(EmailTemplate model, string? actor);
    Task<bool> UpdateAsync(int id, EmailTemplate model, string? actor);
    Task<bool> DeleteAsync(int id, string? actor);
}
