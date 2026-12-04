using Microsoft.EntityFrameworkCore;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Infrastructure.Data;

namespace BakkahHolding.Infrastructure.Services;

public class AgentRoleLookup : IAgentRoleLookup
{
    private readonly ApplicationDbContext _context;
    private HashSet<string>? _cache;   // scoped service: one query per request at most

    public AgentRoleLookup(ApplicationDbContext context) => _context = context;

    public async Task<HashSet<string>> GetAgentRoleEmailsAsync()
    {
        if (_cache != null) return _cache;

        var emails = await (
            from ur in _context.UserRoles
            join r in _context.Roles on ur.RoleId equals r.Id
            join u in _context.Users on ur.UserId equals u.Id
            where r.Name == AppConstants.Roles.Agent && u.Email != null
            select u.Email!).ToListAsync();

        _cache = new HashSet<string>(emails.Select(e => e.Trim()), StringComparer.OrdinalIgnoreCase);
        return _cache;
    }
}
