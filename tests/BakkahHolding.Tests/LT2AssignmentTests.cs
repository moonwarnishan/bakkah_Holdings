using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;

namespace BakkahHolding.Tests;

/// <summary>LT2: manual assignment rules, rule based assignment (priority, match fields, catch-all) and round-robin fairness (team, pool, global).</summary>
public class LT2AssignmentTests
{
    private sealed record Staff(string A, string B, string C, string ViewOnly, string Gone);

    private static async Task<Staff> StaffAsync(LT2World w)
    {
        var keys = new[] { Permissions.Leads.ViewOwn, Permissions.Leads.Edit };
        return new Staff(
            await w.UserAsync("agentA", keys),
            await w.UserAsync("agentB", keys),
            await w.UserAsync("agentC", keys),
            await w.UserAsync("viewonly", Permissions.Leads.ViewOwn),
            await w.InactiveUserAsync("gone", keys));
    }

    private static async Task<LeadAssignmentRule> RuleAsync(LT2World w, string name, int priority, Action<LeadAssignmentRule> configure)
    {
        var rule = new LeadAssignmentRule { Name = name, Priority = priority };
        configure(rule);
        w.Db.LeadAssignmentRules.Add(rule);
        await w.Db.SaveChangesAsync();
        return rule;
    }

    private static Lead Probe(LT2World w, Action<Lead>? tweak = null)
    {
        var lead = new Lead { ReferenceNo = "LT2-PROBE", Name = "Probe", SourceId = w.SourceId, StageId = w.NewStageId };
        tweak?.Invoke(lead);
        return lead;
    }

    /// <summary>A fresh DI scope per call: the round-robin cursor must survive between requests, not live in memory.</summary>
    private static async Task<LeadAssignmentDecision> ResolveInNewScopeAsync(LT2World w, Lead lead)
    {
        using var scope = w.Sp.GetRequiredService<IServiceScopeFactory>().CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ILeadAssignmentService>().ResolveAsync(lead);
    }

    // ------------------------------------------------------------------------------------------ eligibility

    [Fact]
    public async Task Only_active_staff_with_view_and_edit_can_own_leads()
    {
        using var w = await LT2World.StartAsync();
        var s = await StaffAsync(w);
        var ids = (await w.Sp.GetRequiredService<ILeadAssignmentService>().GetAssignableUsersAsync()).Select(u => u.UserId).ToList();

        Assert.Contains(s.A, ids);
        Assert.Contains(s.B, ids);
        Assert.Contains(s.C, ids);
        Assert.DoesNotContain(s.ViewOnly, ids);
        Assert.DoesNotContain(s.Gone, ids);
    }

    [Fact]
    public async Task Assignable_users_report_their_open_lead_load_without_counting_closed_or_merged_leads()
    {
        using var w = await LT2World.StartAsync();
        var s = await StaffAsync(w);
        await w.AddLeadAsync("O1", s.A);
        await w.AddLeadAsync("O2", s.A);
        await w.AddLeadAsync("O3", s.A, l => { l.IsClosed = true; l.StageId = w.WonStageId; });
        var primary = await w.AddLeadAsync("O4", s.B);
        await w.AddLeadAsync("O5", s.B, l => l.MergedIntoLeadId = primary.Id);

        var users = await w.Sp.GetRequiredService<ILeadAssignmentService>().GetAssignableUsersAsync();
        Assert.Equal(2, users.Single(u => u.UserId == s.A).OpenLeads);
        Assert.Equal(1, users.Single(u => u.UserId == s.B).OpenLeads);
        Assert.Equal(0, users.Single(u => u.UserId == s.C).OpenLeads);
    }

    // ------------------------------------------------------------------------------------------ manual

    [Fact]
    public async Task Manual_assignment_validates_the_assignee_team_and_scope_and_writes_the_timeline()
    {
        using var w = await LT2World.StartAsync();
        var s = await StaffAsync(w);
        var lead = await w.AddLeadAsync("M1", null);
        var assign = w.Sp.GetRequiredService<ILeadAssignmentService>();
        var all = LeadScope.All(s.A);

        Assert.Equal("leads.err.assigneeInvalid", (await assign.AssignAsync(lead.Id, s.ViewOnly, null, null, all, s.A)).ErrorKey);
        Assert.Equal("leads.err.assigneeInvalid", (await assign.AssignAsync(lead.Id, s.Gone, null, null, all, s.A)).ErrorKey);
        Assert.Equal("leads.err.assigneeInvalid", (await assign.AssignAsync(lead.Id, "no-such-user", null, null, all, s.A)).ErrorKey);
        Assert.Equal("leads.comm.err.teamNotFound", (await assign.AssignAsync(lead.Id, s.B, 987654, null, all, s.A)).ErrorKey);
        Assert.Null((await w.FreshAsync(lead.Id)).OwnerUserId);

        // out of scope is "not found"
        Assert.Equal("leads.err.notFound", (await assign.AssignAsync(lead.Id, s.B, null, null, LeadScope.Own(s.C), s.C)).ErrorKey);

        var ok = await assign.AssignAsync(lead.Id, s.B, null, "closest agent", all, s.A);
        Assert.True(ok.Success);
        Assert.Equal(s.B, (await w.FreshAsync(lead.Id)).OwnerUserId);
        var row = await w.Db.LeadActivities.AsNoTracking().SingleAsync(a => a.LeadId == lead.Id && a.Type == LeadActivityType.Assigned);
        Assert.Equal(s.A, row.ActorUserId);
        Assert.Contains("closest agent", row.Body);

        // same owner again is a no-op (no second timeline row)
        Assert.True((await assign.AssignAsync(lead.Id, s.B, null, null, all, s.A)).Success);
        Assert.Equal(1, await w.Db.LeadActivities.CountAsync(a => a.LeadId == lead.Id && a.Type == LeadActivityType.Assigned));
    }

    [Fact]
    public async Task After_a_reassignment_the_old_owner_loses_access_and_the_new_owner_gains_it()
    {
        using var w = await LT2World.StartAsync();
        var s = await StaffAsync(w);
        var lead = await w.AddLeadAsync("M2", s.A);
        var leads = w.Sp.GetRequiredService<ILeadService>();

        Assert.NotNull(await leads.GetAsync(lead.Id, await w.ScopeAsync(s.A)));
        Assert.Null(await leads.GetAsync(lead.Id, await w.ScopeAsync(s.B)));

        Assert.True((await w.Sp.GetRequiredService<ILeadAssignmentService>().AssignAsync(lead.Id, s.B, null, null, LeadScope.All("admin"), "admin")).Success);

        Assert.Null(await leads.GetAsync(lead.Id, await w.ScopeAsync(s.A)));
        Assert.NotNull(await leads.GetAsync(lead.Id, await w.ScopeAsync(s.B)));
    }

    [Fact]
    public async Task Auto_assign_applies_the_decision_and_fails_cleanly_when_nobody_matches()
    {
        using var w = await LT2World.StartAsync();
        var s = await StaffAsync(w);
        var lead = await w.AddLeadAsync("M3", null);
        var assign = w.Sp.GetRequiredService<ILeadAssignmentService>();
        var all = LeadScope.All("admin");

        Assert.Equal("leads.comm.err.noAssignee", (await assign.AutoAssignAsync(lead.Id, all, "admin")).ErrorKey);

        await RuleAsync(w, "Catch all", 10, r => { r.Strategy = LeadAssignmentStrategy.SpecificUser; r.AssignToUserId = s.C; });
        Assert.True((await assign.AutoAssignAsync(lead.Id, all, "admin")).Success);
        Assert.Equal(s.C, (await w.FreshAsync(lead.Id)).OwnerUserId);
    }

    // ------------------------------------------------------------------------------------------ rules

    [Fact]
    public async Task A_specific_rule_beats_the_catch_all_whatever_the_priority_numbers_say()
    {
        using var w = await LT2World.StartAsync();
        var s = await StaffAsync(w);
        await RuleAsync(w, "Catch all", 1, r => { r.Strategy = LeadAssignmentStrategy.SpecificUser; r.AssignToUserId = s.B; });
        var phoneRule = await RuleAsync(w, "Phone leads", 90, r =>
        {
            r.Strategy = LeadAssignmentStrategy.SpecificUser; r.AssignToUserId = s.A; r.MatchSourceId = w.PhoneSourceId;
        });
        var assign = w.Sp.GetRequiredService<ILeadAssignmentService>();

        var phone = await assign.ResolveAsync(Probe(w, l => l.SourceId = w.PhoneSourceId));
        Assert.Equal(s.A, phone.UserId);
        Assert.Equal(phoneRule.Id, phone.RuleId);

        var other = await assign.ResolveAsync(Probe(w, l => l.SourceId = w.WalkInSourceId));
        Assert.Equal(s.B, other.UserId);
    }

    [Fact]
    public async Task Among_matching_specific_rules_the_lowest_priority_number_wins()
    {
        using var w = await LT2World.StartAsync();
        var s = await StaffAsync(w);
        await RuleAsync(w, "Second", 20, r => { r.AssignToUserId = s.A; r.MatchSourceId = w.PhoneSourceId; });
        var first = await RuleAsync(w, "First", 10, r => { r.AssignToUserId = s.C; r.MatchSourceId = w.PhoneSourceId; });

        var decision = await w.Sp.GetRequiredService<ILeadAssignmentService>().ResolveAsync(Probe(w, l => l.SourceId = w.PhoneSourceId));
        Assert.Equal(s.C, decision.UserId);
        Assert.Equal(first.Id, decision.RuleId);
    }

    [Fact]
    public async Task Rules_match_on_interest_area_project_service_and_property()
    {
        using var w = await LT2World.StartAsync();
        var s = await StaffAsync(w);
        await RuleAsync(w, "Buyers", 10, r => { r.AssignToUserId = s.A; r.MatchInterestType = LeadInterestType.BuyProperty; });
        await RuleAsync(w, "Gulshan", 20, r => { r.AssignToUserId = s.B; r.MatchAreaContains = "gulshan"; });
        await RuleAsync(w, "Project 5", 30, r => { r.AssignToUserId = s.C; r.MatchProjectId = 5; });
        await RuleAsync(w, "Service 9", 40, r => { r.AssignToUserId = s.A; r.MatchServiceItemId = 9; });
        await RuleAsync(w, "Property 7", 50, r => { r.AssignToUserId = s.B; r.MatchPropertyId = 7; });
        var assign = w.Sp.GetRequiredService<ILeadAssignmentService>();

        Assert.Equal(s.A, (await assign.ResolveAsync(Probe(w, l => l.InterestType = LeadInterestType.BuyProperty))).UserId);
        Assert.Equal(s.B, (await assign.ResolveAsync(Probe(w, l => l.PreferredArea = "North GULSHAN avenue"))).UserId);
        Assert.Equal(s.C, (await assign.ResolveAsync(Probe(w, l => l.ProjectId = 5))).UserId);
        Assert.Equal(s.A, (await assign.ResolveAsync(Probe(w, l => l.ServiceItemId = 9))).UserId);
        Assert.Equal(s.B, (await assign.ResolveAsync(Probe(w, l => l.PropertyId = 7))).UserId);

        // nothing matches and no round-robin: no decision (the lead stays unassigned for the managers)
        var none = await assign.ResolveAsync(Probe(w, l => { l.ProjectId = 6; l.PreferredArea = "Dhanmondi"; }));
        Assert.Null(none.UserId);

        // two rules match: the lower priority number wins
        Assert.Equal(s.A, (await assign.ResolveAsync(Probe(w, l => { l.InterestType = LeadInterestType.BuyProperty; l.ProjectId = 5; }))).UserId);
        // every set field must match (AND), not any
        await RuleAsync(w, "Phone and project 6", 5, r => { r.AssignToUserId = s.C; r.MatchSourceId = w.PhoneSourceId; r.MatchProjectId = 6; });
        Assert.NotEqual(s.C, (await assign.ResolveAsync(Probe(w, l => { l.SourceId = w.PhoneSourceId; l.ProjectId = 7; }))).UserId);
    }

    [Fact]
    public async Task Inactive_rules_and_rules_pointing_at_ineligible_users_are_skipped()
    {
        using var w = await LT2World.StartAsync();
        var s = await StaffAsync(w);
        await RuleAsync(w, "Inactive", 1, r => { r.AssignToUserId = s.A; r.MatchSourceId = w.PhoneSourceId; r.IsActive = false; });
        await RuleAsync(w, "To a deactivated user", 2, r => { r.AssignToUserId = s.Gone; r.MatchSourceId = w.PhoneSourceId; });
        await RuleAsync(w, "To a view-only user", 3, r => { r.AssignToUserId = s.ViewOnly; r.MatchSourceId = w.PhoneSourceId; });
        var fallback = await RuleAsync(w, "Fallback", 4, r => { r.AssignToUserId = s.B; });

        var decision = await w.Sp.GetRequiredService<ILeadAssignmentService>().ResolveAsync(Probe(w, l => l.SourceId = w.PhoneSourceId));
        Assert.Equal(s.B, decision.UserId);
        Assert.Equal(fallback.Id, decision.RuleId);
    }

    [Fact]
    public async Task Saving_a_rule_rejects_ineligible_users_unknown_teams_and_empty_pools()
    {
        using var w = await LT2World.StartAsync();
        var s = await StaffAsync(w);
        var assign = w.Sp.GetRequiredService<ILeadAssignmentService>();

        Assert.Equal("leads.err.assigneeInvalid", (await assign.SaveRuleAsync(
            new LeadAssignmentRule { Name = "r1", Strategy = LeadAssignmentStrategy.SpecificUser, AssignToUserId = s.ViewOnly }, Array.Empty<string>(), "admin")).ErrorKey);
        Assert.Equal("leads.comm.err.poolEmpty", (await assign.SaveRuleAsync(
            new LeadAssignmentRule { Name = "r2", Strategy = LeadAssignmentStrategy.RoundRobinPool }, Array.Empty<string>(), "admin")).ErrorKey);
        Assert.Equal("leads.err.assigneeInvalid", (await assign.SaveRuleAsync(
            new LeadAssignmentRule { Name = "r3", Strategy = LeadAssignmentStrategy.RoundRobinPool }, new[] { s.A, s.Gone }, "admin")).ErrorKey);
        Assert.Equal("leads.comm.err.teamNotFound", (await assign.SaveRuleAsync(
            new LeadAssignmentRule { Name = "r4", Strategy = LeadAssignmentStrategy.RoundRobinTeam, TeamId = 424242 }, Array.Empty<string>(), "admin")).ErrorKey);
        Assert.Equal("leads.comm.err.ruleNameRequired", (await assign.SaveRuleAsync(
            new LeadAssignmentRule { Name = "  ", Strategy = LeadAssignmentStrategy.SpecificUser, AssignToUserId = s.A }, Array.Empty<string>(), "admin")).ErrorKey);
        Assert.True((await assign.SaveRuleAsync(
            new LeadAssignmentRule { Name = "good", Strategy = LeadAssignmentStrategy.SpecificUser, AssignToUserId = s.A }, Array.Empty<string>(), "admin")).Success);
    }

    // ------------------------------------------------------------------------------------------ round robin

    [Fact]
    public async Task Team_round_robin_is_fair_cyclic_and_skips_ineligible_members()
    {
        using var w = await LT2World.StartAsync();
        var s = await StaffAsync(w);
        var team = new LeadTeam { NameEn = "Sales", NameBn = "বিক্রয়", ManagerUserId = s.A };
        w.Db.LeadTeams.Add(team);
        await w.Db.SaveChangesAsync();
        foreach (var member in new[] { s.A, s.B, s.C, s.ViewOnly, s.Gone })
            w.Db.LeadTeamMembers.Add(new LeadTeamMember { TeamId = team.Id, UserId = member });
        await w.Db.SaveChangesAsync();
        var rule = await RuleAsync(w, "Team rotation", 10, r => { r.Strategy = LeadAssignmentStrategy.RoundRobinTeam; r.TeamId = team.Id; });

        var picks = new List<string>();
        for (var i = 0; i < 9; i++)
        {
            var d = await ResolveInNewScopeAsync(w, Probe(w));
            Assert.NotNull(d.UserId);
            Assert.Equal(rule.Id, d.RuleId);
            Assert.Equal(team.Id, d.TeamId);
            picks.Add(d.UserId!);
        }

        Assert.All(new[] { s.A, s.B, s.C }, u => Assert.Equal(3, picks.Count(p => p == u)));
        Assert.DoesNotContain(s.ViewOnly, picks);
        Assert.DoesNotContain(s.Gone, picks);
        Assert.Equal(3, picks.Take(3).Distinct().Count());
        Assert.Equal(picks.Take(3), picks.Skip(3).Take(3));
        Assert.Equal(picks.Take(3), picks.Skip(6).Take(3));
    }

    [Fact]
    public async Task Pool_round_robin_follows_the_pool_order_and_skips_inactive_pool_members()
    {
        using var w = await LT2World.StartAsync();
        var s = await StaffAsync(w);
        var rule = await RuleAsync(w, "Pool", 10, r =>
        {
            r.Strategy = LeadAssignmentStrategy.RoundRobinPool;
            r.Pool.Add(new LeadAssignmentPoolMember { UserId = s.B, SortOrder = 2 });
            r.Pool.Add(new LeadAssignmentPoolMember { UserId = s.A, SortOrder = 1 });
            r.Pool.Add(new LeadAssignmentPoolMember { UserId = s.C, SortOrder = 3, IsActive = false });
            r.Pool.Add(new LeadAssignmentPoolMember { UserId = s.Gone, SortOrder = 4 });
        });

        var picks = new List<string>();
        for (var i = 0; i < 6; i++) picks.Add((await ResolveInNewScopeAsync(w, Probe(w))).UserId!);

        Assert.Equal(new[] { s.A, s.B, s.A, s.B, s.A, s.B }, picks);
        Assert.NotNull((await w.Db.LeadAssignmentRules.AsNoTracking().FirstAsync(r => r.Id == rule.Id)).LastAssignedUserId);
    }

    [Fact]
    public async Task Independent_rules_keep_independent_round_robin_cursors()
    {
        using var w = await LT2World.StartAsync();
        var s = await StaffAsync(w);
        await RuleAsync(w, "Phone pool", 10, r =>
        {
            r.Strategy = LeadAssignmentStrategy.RoundRobinPool; r.MatchSourceId = w.PhoneSourceId;
            r.Pool.Add(new LeadAssignmentPoolMember { UserId = s.A, SortOrder = 1 });
            r.Pool.Add(new LeadAssignmentPoolMember { UserId = s.B, SortOrder = 2 });
        });
        await RuleAsync(w, "Walk-in pool", 20, r =>
        {
            r.Strategy = LeadAssignmentStrategy.RoundRobinPool; r.MatchSourceId = w.WalkInSourceId;
            r.Pool.Add(new LeadAssignmentPoolMember { UserId = s.B, SortOrder = 1 });
            r.Pool.Add(new LeadAssignmentPoolMember { UserId = s.C, SortOrder = 2 });
        });

        var phone1 = (await ResolveInNewScopeAsync(w, Probe(w, l => l.SourceId = w.PhoneSourceId))).UserId;
        var walk1 = (await ResolveInNewScopeAsync(w, Probe(w, l => l.SourceId = w.WalkInSourceId))).UserId;
        var phone2 = (await ResolveInNewScopeAsync(w, Probe(w, l => l.SourceId = w.PhoneSourceId))).UserId;
        var walk2 = (await ResolveInNewScopeAsync(w, Probe(w, l => l.SourceId = w.WalkInSourceId))).UserId;

        Assert.Equal(new[] { s.A, s.B }, new[] { phone1, phone2 });
        Assert.Equal(new[] { s.B, s.C }, new[] { walk1, walk2 });
    }

    [Fact]
    public async Task Global_round_robin_is_off_by_default_and_fair_when_enabled()
    {
        using var w = await LT2World.StartAsync();
        await StaffAsync(w);
        var assign = w.Sp.GetRequiredService<ILeadAssignmentService>();

        Assert.Null((await assign.ResolveAsync(Probe(w))).UserId); // default: off

        var settings = w.Sp.GetRequiredService<ILeadSettingsService>();
        var model = await settings.GetAsync();
        model.RoundRobinEnabled = true;
        await settings.SaveAsync(model, "admin");

        var eligible = (await assign.GetAssignableUsersAsync()).Select(u => u.UserId).ToList();
        Assert.True(eligible.Count >= 3);

        var counts = eligible.ToDictionary(u => u, _ => 0);
        for (var i = 0; i < eligible.Count * 2; i++)
        {
            var d = await ResolveInNewScopeAsync(w, Probe(w));
            Assert.NotNull(d.UserId);
            Assert.True(counts.ContainsKey(d.UserId!), "round-robin picked a user who may not own leads");
            counts[d.UserId!]++;
            // like lead creation: the new lead is saved with its owner before the next one arrives
            await w.AddLeadAsync("RR" + i, d.UserId);
        }
        Assert.All(counts.Values, c => Assert.Equal(2, c));
    }

    [Fact]
    public async Task Round_robin_never_picks_a_user_who_lost_the_permission_after_the_rule_was_saved()
    {
        using var w = await LT2World.StartAsync();
        var s = await StaffAsync(w);
        await RuleAsync(w, "Pool", 10, r =>
        {
            r.Strategy = LeadAssignmentStrategy.RoundRobinPool;
            r.Pool.Add(new LeadAssignmentPoolMember { UserId = s.A, SortOrder = 1 });
            r.Pool.Add(new LeadAssignmentPoolMember { UserId = s.B, SortOrder = 2 });
        });

        // B is demoted to view-only at runtime: the next picks must all be A
        await w.Sp.GetRequiredService<IRolePermissionService>().SetRolePermissionsAsync(w.RoleOf[s.B], new[] { Permissions.Leads.ViewOwn });
        for (var i = 0; i < 4; i++) Assert.Equal(s.A, (await ResolveInNewScopeAsync(w, Probe(w))).UserId);
    }
}
