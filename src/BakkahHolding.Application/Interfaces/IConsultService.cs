using BakkahHolding.Domain.Entities;

namespace BakkahHolding.Application.Interfaces;

public interface IConsultService
{
    Task<Consult> SubmitConsultAsync(Consult consult);
    Task<IEnumerable<Consult>> GetAllConsultsAsync();
    Task<Consult?> GetConsultByIdAsync(int id);
    Task MarkAsReadAsync(int id);
    Task MarkAsRepliedAsync(int id);

    // Admin: Consult CRUD
    Task<(IEnumerable<Consult> Consults, int TotalItems)> GetConsultsPagedAsync(ConsultStatus? status, int page, int pageSize);
    Task<int> GetUnreadCountAsync();
    Task<Consult?> GetConsultDetailsAndMarkReadAsync(int id);
    Task<bool> DeleteConsultAsync(int id, string? deletedBy);
}
