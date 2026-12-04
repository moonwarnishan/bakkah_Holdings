using Microsoft.EntityFrameworkCore;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Application.Services.Leads;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Infrastructure.Data;

namespace BakkahHolding.Infrastructure.Services.Leads;

/// <summary>
/// Permission based lead visibility (LM4). The widest of leads.view.all / leads.view.team / leads.view.own the user holds decides the
/// scope (SuperAdmin holds every key, so it resolves to All). The query part is <see cref="LeadScopeFilter"/>, so there is exactly
/// one definition of "who may see which lead".
/// </summary>
public sealed class LeadVisibility : ILeadVisibility
{
    private readonly IPermissionService _permissions;
    private readonly ApplicationDbContext _db;

    public LeadVisibility(IPermissionService permissions, ApplicationDbContext db)
    {
        _permissions = permissions;
        _db = db;
    }

    public async Task<LeadScope> GetScopeAsync(string userId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(userId)) return LeadScope.None(string.Empty);

        var keys = await _permissions.GetUserPermissionsAsync(userId, ct);

        if (keys.Contains(Permissions.Leads.ViewAll)) return LeadScope.All(userId);
        if (keys.Contains(Permissions.Leads.ViewTeam)) return await BuildTeamScopeAsync(userId, ct);
        if (keys.Contains(Permissions.Leads.ViewOwn)) return LeadScope.Own(userId);
        return LeadScope.None(userId);
    }

    public IQueryable<Lead> Apply(IQueryable<Lead> query, LeadScope scope) => LeadScopeFilter.Apply(query, scope);

    public bool CanAccess(Lead lead, LeadScope scope) => LeadScopeFilter.CanAccess(lead, scope);

    public async Task<bool> CanAccessAsync(int leadId, LeadScope scope, CancellationToken ct = default) =>
        await LeadScopeFilter.Apply(_db.Leads.AsNoTracking().Where(l => l.Id == leadId), scope).AnyAsync(ct);

    /// <summary>Teams the user belongs to or manages (active, not deleted), and every member / manager of those teams.</summary>
    private async Task<LeadScope> BuildTeamScopeAsync(string userId, CancellationToken ct)
    {
        var teams = await _db.LeadTeams.AsNoTracking()
            .Where(t => t.IsActive && (t.ManagerUserId == userId || t.Members.Any(m => m.UserId == userId)))
            .Select(t => new { t.Id, t.ManagerUserId })
            .ToListAsync(ct);

        if (teams.Count == 0) return new LeadScope(LeadScopeLevel.Team, userId, Array.Empty<string>(), Array.Empty<int>());

        var teamIds = teams.Select(t => t.Id).ToList();
        var memberIds = await _db.LeadTeamMembers.AsNoTracking()
            .Where(m => teamIds.Contains(m.TeamId))
            .Select(m => m.UserId)
            .ToListAsync(ct);

        var users = memberIds
            .Concat(teams.Where(t => !string.IsNullOrEmpty(t.ManagerUserId)).Select(t => t.ManagerUserId!))
            .Where(u => u != userId)
            .Distinct()
            .ToList();

        return new LeadScope(LeadScopeLevel.Team, userId, users, teamIds);
    }
}
