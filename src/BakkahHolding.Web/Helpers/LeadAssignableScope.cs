using BakkahHolding.Application.Interfaces;

namespace BakkahHolding.Web.Helpers;

/// <summary>
/// People pickers (owner filter, task assignee) must not expose the company roster to a team-scope viewer: for Team scope the list is
/// limited to the viewer and the members of their teams; All scope keeps the full list.
/// </summary>
public static class LeadAssignableScope
{
    public static IReadOnlyList<LeadAssignableUser> Restrict(IReadOnlyList<LeadAssignableUser> users, LeadScope scope)
    {
        if (scope.Level == LeadScopeLevel.All) return users;
        var allowed = new HashSet<string>(scope.TeamUserIds, StringComparer.Ordinal) { scope.UserId };
        return users.Where(u => allowed.Contains(u.UserId)).ToList();
    }
}
