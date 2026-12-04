using Microsoft.EntityFrameworkCore;
using BakkahHolding.Application.Services.Leads;
using BakkahHolding.Infrastructure.Data;

namespace BakkahHolding.Infrastructure.Services.Leads;

/// <summary>Read-only pick lists for the LM4 admin screens.</summary>
public sealed class LeadCommLookupService : ILeadCommLookupService
{
    private readonly ApplicationDbContext _db;

    public LeadCommLookupService(ApplicationDbContext db) => _db = db;

    public async Task<IReadOnlyList<LeadPickOption>> GetProjectOptionsAsync(CancellationToken ct = default) =>
        await _db.Projects.AsNoTracking().OrderBy(p => p.Title).Take(500)
            .Select(p => new LeadPickOption(p.Id, p.Title, p.TitleBn)).ToListAsync(ct);

    public async Task<IReadOnlyList<LeadPickOption>> GetServiceOptionsAsync(CancellationToken ct = default) =>
        await _db.ServiceItems.AsNoTracking().OrderBy(s => s.NameEn).Take(500)
            .Select(s => new LeadPickOption(s.Id, s.NameEn, s.NameBn)).ToListAsync(ct);

    public async Task<IReadOnlyDictionary<int, string>> GetPropertyTitlesAsync(IEnumerable<int> ids, CancellationToken ct = default)
    {
        var list = ids.Distinct().ToList();
        if (list.Count == 0) return new Dictionary<int, string>();
        return await _db.Properties.AsNoTracking().Where(p => list.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Title, ct);
    }

    public async Task<IReadOnlyList<LeadPickOption>> GetEmailTemplatesAsync(CancellationToken ct = default) =>
        await _db.EmailTemplates.AsNoTracking().Where(t => t.IsActive).OrderBy(t => t.Name)
            .Select(t => new LeadPickOption(t.Id, t.Name, null)).ToListAsync(ct);

    public async Task<IReadOnlyDictionary<string, string>> GetUserNamesAsync(IEnumerable<string> userIds, CancellationToken ct = default)
    {
        var list = userIds.Where(u => !string.IsNullOrEmpty(u)).Distinct().ToList();
        if (list.Count == 0) return new Dictionary<string, string>();
        var rows = await _db.Users.AsNoTracking().Where(u => list.Contains(u.Id))
            .Select(u => new { u.Id, u.FirstName, u.LastName, u.Email, u.UserName }).ToListAsync(ct);
        return rows.ToDictionary(u => u.Id, u =>
        {
            var n = $"{u.FirstName} {u.LastName}".Trim();
            return n.Length > 0 ? n : (u.Email ?? u.UserName ?? u.Id);
        });
    }
}
