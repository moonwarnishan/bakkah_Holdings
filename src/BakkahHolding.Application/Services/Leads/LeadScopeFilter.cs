using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Entities;

namespace BakkahHolding.Application.Services.Leads;

/// <summary>
/// The query side of visibility (FOUNDATION-OWNED). ILeadVisibility.Apply delegates here; any service that already has a
/// scope may call it directly. Merged-away leads are NOT hidden here (lists filter MergedIntoLeadId themselves).
/// </summary>
public static class LeadScopeFilter
{
    public static IQueryable<Lead> Apply(IQueryable<Lead> query, LeadScope scope)
    {
        switch (scope.Level)
        {
            case LeadScopeLevel.All:
                return query;
            case LeadScopeLevel.Team:
            {
                var me = scope.UserId;
                var users = scope.TeamUserIds.ToList();
                var teams = scope.TeamIds.ToList();
                return query.Where(l => l.OwnerUserId == me || l.CreatedByUserId == me
                    || (l.OwnerUserId != null && users.Contains(l.OwnerUserId))
                    || (l.TeamId != null && teams.Contains(l.TeamId.Value)));
            }
            case LeadScopeLevel.Own:
            {
                var me = scope.UserId;
                return query.Where(l => l.OwnerUserId == me || l.CreatedByUserId == me);
            }
            default:
                return query.Where(l => false);
        }
    }

    public static bool CanAccess(Lead lead, LeadScope scope) => scope.Level switch
    {
        LeadScopeLevel.All => true,
        LeadScopeLevel.Team => lead.OwnerUserId == scope.UserId || lead.CreatedByUserId == scope.UserId
            || (lead.OwnerUserId != null && scope.TeamUserIds.Contains(lead.OwnerUserId))
            || (lead.TeamId != null && scope.TeamIds.Contains(lead.TeamId.Value)),
        LeadScopeLevel.Own => lead.OwnerUserId == scope.UserId || lead.CreatedByUserId == scope.UserId,
        _ => false
    };
}
