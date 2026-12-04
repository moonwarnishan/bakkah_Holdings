using BakkahHolding.Application.Interfaces;
using BakkahHolding.Web.ViewModels.Leads;

namespace BakkahHolding.Web.Services.Leads.Pipeline;

/// <summary>
/// LM2: dropdown data of the lead list / board filters. Owners and teams are only loaded for viewers whose scope is wider than
/// "own" (nobody else's leads are visible to them anyway, so the filters would be meaningless and would list colleagues).
/// </summary>
public sealed class LeadFilterOptionsBuilder
{
    private readonly ILeadLookupService _lookup;
    private readonly ILeadAssignmentService _assignment;
    private readonly ILeadSettingsService _settings;

    public LeadFilterOptionsBuilder(ILeadLookupService lookup, ILeadAssignmentService assignment, ILeadSettingsService settings)
    {
        _lookup = lookup;
        _assignment = assignment;
        _settings = settings;
    }

    public async Task<LeadFilterOptions> BuildAsync(LeadScope scope, CancellationToken ct = default)
    {
        var canSeeOthers = scope.Level >= LeadScopeLevel.Team;
        var settings = await _settings.GetAsync(ct);
        IReadOnlyList<LeadOwnerOption> owners = Array.Empty<LeadOwnerOption>();
        IReadOnlyList<Domain.Entities.LeadTeam> teams = Array.Empty<Domain.Entities.LeadTeam>();
        if (canSeeOthers)
        {
            var users = BakkahHolding.Web.Helpers.LeadAssignableScope.Restrict(await _assignment.GetAssignableUsersAsync(ct), scope);
            owners = users.Select(u => new LeadOwnerOption(u.UserId, u.DisplayName)).OrderBy(o => o.Name).ToList();
            teams = (await _assignment.GetTeamsAsync(ct)).Where(t => t.IsActive).ToList();
        }
        return new LeadFilterOptions
        {
            Stages = await _lookup.GetStagesAsync(false, ct),
            Sources = await _lookup.GetSourcesAsync(false, ct),
            Tags = await _lookup.GetTagsAsync(false, ct),
            LostReasons = await _lookup.GetLostReasonsAsync(false, ct),
            Owners = owners,
            Teams = teams,
            CanSeeOthers = canSeeOthers,
            StaleDays = settings.StaleDays,
            SlaMinutes = settings.SlaMinutes
        };
    }
}
