using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;

namespace BakkahHolding.Tests;

/// <summary>
/// LT2: permission based lead visibility with REAL runtime roles. Own / team / all scopes are checked on every surface that returns
/// lead data: list, ids, detail, board, export, reports, tasks, mutations, duplicates. Out-of-scope behaves exactly like missing.
/// </summary>
public class LT2VisibilityTests
{
    // ------------------------------------------------------------------------------------------ scope resolution

    [Fact]
    public async Task Scope_follows_the_widest_view_permission_and_is_none_without_any()
    {
        using var w = await LT2World.StartAsync();
        var m = await LT2Matrix.BuildAsync(w);
        var vis = w.Sp.GetRequiredService<ILeadVisibility>();

        Assert.Equal(LeadScopeLevel.Own, (await vis.GetScopeAsync(m.Own1)).Level);
        Assert.Equal(LeadScopeLevel.Own, (await vis.GetScopeAsync(m.Outsider)).Level);
        Assert.Equal(LeadScopeLevel.Team, (await vis.GetScopeAsync(m.Mgr)).Level);
        Assert.Equal(LeadScopeLevel.All, (await vis.GetScopeAsync(m.All)).Level);
        Assert.Equal(LeadScopeLevel.None, (await vis.GetScopeAsync(m.NoLead)).Level);
        Assert.Equal(LeadScopeLevel.None, (await vis.GetScopeAsync("")).Level);
        Assert.Equal(LeadScopeLevel.None, (await vis.GetScopeAsync("no-such-user-id")).Level);

        var superAdmin = await w.SuperAdminAsync();
        Assert.Equal(LeadScopeLevel.All, (await vis.GetScopeAsync(superAdmin)).Level);
    }

    [Fact]
    public async Task Team_scope_contains_the_members_of_the_managed_team_and_never_strangers()
    {
        using var w = await LT2World.StartAsync();
        var m = await LT2Matrix.BuildAsync(w);

        var mgr = await w.ScopeAsync(m.Mgr);
        Assert.Contains(m.Mate, mgr.TeamUserIds);
        Assert.Contains(m.TeamId, mgr.TeamIds);
        Assert.DoesNotContain(m.Own1, mgr.TeamUserIds);
        Assert.DoesNotContain(m.Outsider, mgr.TeamUserIds);
    }

    [Fact]
    public async Task Team_scope_without_an_active_team_degrades_to_own_leads_only()
    {
        using var w = await LT2World.StartAsync();
        var lone = await w.UserAsync("lone", Permissions.Leads.ViewOwn, Permissions.Leads.ViewTeam);
        var inactiveMgr = await w.UserAsync("inactivemgr", Permissions.Leads.ViewOwn, Permissions.Leads.ViewTeam);
        var other = await w.UserAsync("other", Permissions.Leads.ViewOwn, Permissions.Leads.Edit);

        var dead = new LeadTeam { NameEn = "Dead team", ManagerUserId = inactiveMgr, IsActive = false };
        w.Db.LeadTeams.Add(dead);
        await w.Db.SaveChangesAsync();
        w.Db.LeadTeamMembers.Add(new LeadTeamMember { TeamId = dead.Id, UserId = other });
        await w.Db.SaveChangesAsync();

        var mine = await w.AddLeadAsync("L1", lone);
        var othersLead = await w.AddLeadAsync("L2", other);
        var inDead = await w.AddLeadAsync("L3", null, l => l.TeamId = dead.Id);

        var leads = w.Sp.GetRequiredService<ILeadService>();
        foreach (var user in new[] { lone, inactiveMgr })
        {
            var scope = await w.ScopeAsync(user);
            Assert.Equal(LeadScopeLevel.Team, scope.Level);
            Assert.Empty(scope.TeamIds);
            Assert.Empty(scope.TeamUserIds);
            var page = await leads.SearchAsync(new LeadSearchQuery { PageSize = 100 }, scope);
            Assert.DoesNotContain(page.Items, i => i.Id == othersLead.Id || i.Id == inDead.Id);
        }
        var loneScope = await w.ScopeAsync(lone);
        Assert.Equal(new[] { mine.ReferenceNo }, (await leads.SearchAsync(new LeadSearchQuery { PageSize = 100 }, loneScope)).Items.Select(i => i.ReferenceNo));
    }

    [Fact]
    public async Task Changing_the_role_permissions_changes_the_scope_immediately()
    {
        using var w = await LT2World.StartAsync();
        var user = await w.UserAsync("shrink", Permissions.Leads.ViewOwn, Permissions.Leads.ViewAll);
        Assert.Equal(LeadScopeLevel.All, (await w.ScopeAsync(user)).Level);

        await w.Sp.GetRequiredService<IRolePermissionService>().SetRolePermissionsAsync(w.RoleOf[user], new[] { Permissions.Leads.ViewOwn });
        Assert.Equal(LeadScopeLevel.Own, (await w.ScopeAsync(user)).Level);

        await w.Sp.GetRequiredService<IRolePermissionService>().SetRolePermissionsAsync(w.RoleOf[user], new[] { Permissions.Faqs.View });
        Assert.Equal(LeadScopeLevel.None, (await w.ScopeAsync(user)).Level);
    }

    // ------------------------------------------------------------------------------------------ list, ids, detail, board

    [Fact]
    public async Task List_total_and_rows_only_contain_visible_leads_for_every_scope()
    {
        using var w = await LT2World.StartAsync();
        var m = await LT2Matrix.BuildAsync(w);
        var leads = w.Sp.GetRequiredService<ILeadService>();

        foreach (var (user, expected) in m.Cases())
        {
            var scope = await w.ScopeAsync(user);
            var page = await leads.SearchAsync(new LeadSearchQuery { PageSize = 200 }, scope);
            Assert.Equal(expected, page.Items.Select(i => i.ReferenceNo).OrderBy(x => x, StringComparer.Ordinal).ToArray());
            Assert.Equal(expected.Length, page.Total);

            var ids = await leads.SearchIdsAsync(new LeadSearchQuery(), scope, 500);
            Assert.Equal(expected.Length, ids.Count);
        }
    }

    [Fact]
    public async Task Filters_cannot_widen_the_scope_and_never_reveal_foreign_leads_or_counts()
    {
        using var w = await LT2World.StartAsync();
        var m = await LT2Matrix.BuildAsync(w);
        var leads = w.Sp.GetRequiredService<ILeadService>();
        var scope = await w.ScopeAsync(m.Own1);

        var attempts = new[]
        {
            new LeadSearchQuery { OwnerUserId = m.Outsider },
            new LeadSearchQuery { Q = m.X1.Name },
            new LeadSearchQuery { Q = m.X1.Phone },
            new LeadSearchQuery { Q = m.X1.Email },
            new LeadSearchQuery { Q = m.X1.ReferenceNo },
            new LeadSearchQuery { Unassigned = true },
            new LeadSearchQuery { TeamId = m.TeamId },
            new LeadSearchQuery { IncludeMerged = true, OwnerUserId = m.Outsider },
            new LeadSearchQuery { Mine = false, OwnerUserId = m.Mate }
        };
        foreach (var q in attempts)
        {
            q.PageSize = 100;
            var page = await leads.SearchAsync(q, scope);
            Assert.Equal(0, page.Total);
            Assert.Empty(page.Items);
        }

        // the unfiltered total is exactly the visible count (no hidden remainder shows through paging)
        var all = await leads.SearchAsync(new LeadSearchQuery { PageSize = 1 }, scope);
        Assert.Equal(2, all.Total);
        Assert.Single(all.Items);
    }

    [Fact]
    public async Task Detail_lookup_returns_null_for_foreign_missing_and_unauthorised_alike()
    {
        using var w = await LT2World.StartAsync();
        var m = await LT2Matrix.BuildAsync(w);
        var leads = w.Sp.GetRequiredService<ILeadService>();
        var visibility = w.Sp.GetRequiredService<ILeadVisibility>();

        foreach (var (user, expected) in m.Cases())
        {
            var scope = await w.ScopeAsync(user);
            foreach (var lead in m.EveryLead)
            {
                var canSee = expected.Contains(lead.ReferenceNo);
                Assert.Equal(canSee, await leads.GetAsync(lead.Id, scope) != null);
                Assert.Equal(canSee, await visibility.CanAccessAsync(lead.Id, scope));
                Assert.Equal(canSee, visibility.CanAccess(lead, scope));
            }
            Assert.Null(await leads.GetAsync(987654, scope));
        }
    }

    [Fact]
    public async Task Source_history_and_consents_of_a_foreign_lead_are_empty()
    {
        using var w = await LT2World.StartAsync();
        var m = await LT2Matrix.BuildAsync(w);
        var leads = w.Sp.GetRequiredService<ILeadService>();
        w.Db.LeadSourceHistories.Add(new LeadSourceHistory { LeadId = m.X1.Id, SourceId = w.SourceId, IsInitial = true });
        w.Db.LeadConsents.Add(new LeadConsent { LeadId = m.X1.Id, ConsentText = "I agree", GivenAt = DateTime.UtcNow });
        await w.Db.SaveChangesAsync();

        var own1 = await w.ScopeAsync(m.Own1);
        Assert.Empty(await leads.GetSourceHistoryAsync(m.X1.Id, own1));
        Assert.Empty(await leads.GetConsentsAsync(m.X1.Id, own1));

        var owner = await w.ScopeAsync(m.Outsider);
        Assert.Single(await leads.GetSourceHistoryAsync(m.X1.Id, owner));
        Assert.Single(await leads.GetConsentsAsync(m.X1.Id, owner));
    }

    [Fact]
    public async Task Kanban_board_only_shows_and_counts_visible_leads()
    {
        using var w = await LT2World.StartAsync();
        var m = await LT2Matrix.BuildAsync(w);
        var pipeline = w.Sp.GetRequiredService<ILeadPipelineService>();

        foreach (var (user, expected) in m.Cases())
        {
            var scope = await w.ScopeAsync(user);
            var board = await pipeline.GetBoardAsync(new LeadSearchQuery(), scope);
            var shown = board.Columns.SelectMany(c => c.Items).Select(i => i.ReferenceNo).OrderBy(x => x, StringComparer.Ordinal).ToArray();
            Assert.Equal(expected, shown);
            Assert.Equal(expected.Length, board.Columns.Sum(c => c.Total));
        }
    }

    // ------------------------------------------------------------------------------------------ export

    [Fact]
    public async Task Csv_export_only_contains_visible_leads_and_never_widens_with_filters()
    {
        using var w = await LT2World.StartAsync();
        var m = await LT2Matrix.BuildAsync(w);
        var export = w.Sp.GetRequiredService<ILeadImportExportService>();

        foreach (var (user, expected) in m.Cases())
        {
            var scope = await w.ScopeAsync(user);
            var csv = LT2Text.Utf8(await export.ExportAsync(new LeadSearchQuery(), scope, user));
            foreach (var lead in m.EveryLead)
            {
                var present = csv.Contains(lead.ReferenceNo, StringComparison.Ordinal);
                Assert.Equal(expected.Contains(lead.ReferenceNo), present);
                Assert.Equal(expected.Contains(lead.ReferenceNo), csv.Contains(lead.Phone!, StringComparison.Ordinal));
                Assert.Equal(expected.Contains(lead.ReferenceNo), csv.Contains(lead.Email!, StringComparison.Ordinal));
            }
        }

        // filters that point at somebody else's leads still export nothing
        var own = await w.ScopeAsync(m.Own1);
        var aimed = LT2Text.Utf8(await export.ExportAsync(new LeadSearchQuery { OwnerUserId = m.Outsider, Q = m.X1.Name }, own, m.Own1));
        Assert.DoesNotContain(m.X1.ReferenceNo, aimed);
        Assert.DoesNotContain(m.A1.ReferenceNo, aimed);
    }

    // ------------------------------------------------------------------------------------------ reports

    [Fact]
    public async Task Reports_are_computed_from_visible_leads_only()
    {
        using var w = await LT2World.StartAsync();
        var m = await LT2Matrix.BuildAsync(w);
        var reports = w.Sp.GetRequiredService<ILeadReportService>();
        var filter = new LeadReportFilter();

        foreach (var (user, expected) in m.Cases())
        {
            var scope = await w.ScopeAsync(user);
            var summary = await reports.GetSummaryAsync(filter, scope);
            Assert.Equal(expected.Length, summary.Total);
            Assert.Equal(expected.Length, summary.Open);
            Assert.Equal(0, summary.Won);

            Assert.Equal(expected.Length, (await reports.GetFunnelAsync(filter, scope)).Sum(r => r.Count));
            Assert.Equal(expected.Length, (await reports.GetConversionAsync(LeadReportDimension.Source, filter, scope)).Sum(r => r.Total));
            Assert.Equal(expected.Length, (await reports.GetConversionAsync(LeadReportDimension.Stage, filter, scope)).Sum(r => r.Total));
            Assert.True((await reports.GetAgingAsync(filter, scope)).Sum(b => b.Count) <= expected.Length);
            Assert.True((await reports.GetForecastAsync(filter, scope)).Sum(r => r.Count) <= expected.Length);
            Assert.Equal(0, (await reports.GetLostReasonsAsync(filter, scope)).Sum(r => r.Count));
        }
    }

    [Fact]
    public async Task Report_filters_cannot_widen_the_scope()
    {
        using var w = await LT2World.StartAsync();
        var m = await LT2Matrix.BuildAsync(w);
        var reports = w.Sp.GetRequiredService<ILeadReportService>();
        var own = await w.ScopeAsync(m.Own1);

        var aimedAtOutsider = new LeadReportFilter(OwnerUserId: m.Outsider);
        Assert.Equal(0, (await reports.GetSummaryAsync(aimedAtOutsider, own)).Total);
        Assert.Equal(0, (await reports.GetFunnelAsync(aimedAtOutsider, own)).Sum(r => r.Count));
        Assert.Equal(0, (await reports.GetConversionAsync(LeadReportDimension.Agent, aimedAtOutsider, own)).Sum(r => r.Total));

        var aimedAtTeam = new LeadReportFilter(TeamId: m.TeamId);
        Assert.Equal(0, (await reports.GetSummaryAsync(aimedAtTeam, own)).Total);

        // wide dates change nothing for an own scope
        var wide = new LeadReportFilter(FromUtc: DateTime.UtcNow.AddYears(-5), ToUtc: DateTime.UtcNow.AddDays(1));
        Assert.Equal(2, (await reports.GetSummaryAsync(wide, own)).Total);
    }

    [Fact]
    public async Task Won_and_lost_numbers_in_reports_do_not_include_foreign_closed_leads()
    {
        using var w = await LT2World.StartAsync();
        var m = await LT2Matrix.BuildAsync(w);
        var reports = w.Sp.GetRequiredService<ILeadReportService>();

        await w.AddLeadAsync("W1", m.Outsider, l =>
        {
            l.StageId = w.WonStageId; l.IsClosed = true; l.ClosedAt = DateTime.UtcNow; l.ExpectedValue = 9_000_000m;
        });
        await w.AddLeadAsync("W2", m.Outsider, l =>
        {
            l.StageId = w.LostStageId; l.IsClosed = true; l.ClosedAt = DateTime.UtcNow;
        });

        var own = await w.ScopeAsync(m.Own1);
        var s = await reports.GetSummaryAsync(new LeadReportFilter(), own);
        Assert.Equal(2, s.Total);
        Assert.Equal(0, s.Won);
        Assert.Equal(0, s.Lost);
        Assert.Equal(0m, s.WonValue);
        Assert.Equal(0, (await reports.GetLostReasonsAsync(new LeadReportFilter(), own)).Sum(r => r.Count));

        var all = await reports.GetSummaryAsync(new LeadReportFilter(), await w.ScopeAsync(m.All));
        Assert.Equal(1, all.Won);
        Assert.Equal(1, all.Lost);
    }

    // ------------------------------------------------------------------------------------------ mutations (IDOR)

    [Fact]
    public async Task Every_lead_mutation_against_a_foreign_lead_fails_and_changes_nothing()
    {
        using var w = await LT2World.StartAsync();
        var m = await LT2Matrix.BuildAsync(w);
        var own1 = await w.ScopeAsync(m.Own1);
        var x1 = m.X1;

        var pipeline = w.Sp.GetRequiredService<ILeadPipelineService>();
        var leads = w.Sp.GetRequiredService<ILeadService>();
        var assign = w.Sp.GetRequiredService<ILeadAssignmentService>();
        var scoring = w.Sp.GetRequiredService<ILeadScoringService>();
        var activity = w.Sp.GetRequiredService<ILeadActivityService>();

        Assert.False((await pipeline.MoveToStageAsync(x1.Id, w.ContactedStageId, null, null, own1, m.Own1)).Success);
        Assert.False((await pipeline.SetTemperatureAsync(x1.Id, LeadTemperature.Hot, own1, m.Own1)).Success);
        Assert.False((await pipeline.SetTagsAsync(x1.Id, new int[0], own1, m.Own1)).Success);
        Assert.False((await pipeline.ReopenAsync(x1.Id, null, own1, m.Own1)).Success);
        Assert.False((await assign.AssignAsync(x1.Id, m.Own1, null, "take it", own1, m.Own1)).Success);
        Assert.False((await assign.AutoAssignAsync(x1.Id, own1, m.Own1)).Success);
        Assert.False((await scoring.SetManualAsync(x1.Id, 99, LeadTemperature.Hot, false, own1, m.Own1)).Success);
        Assert.False((await leads.DeleteAsync(x1.Id, own1, m.Own1)).Success);
        Assert.False((await leads.AnonymizeAsync(x1.Id, own1, m.Own1)).Success);
        Assert.False((await leads.UpdateAsync(x1.Id, new LeadUpdate { Name = "Hijacked" }, own1, m.Own1)).Success);
        Assert.False((await activity.LogAsync(new LeadActivityRequest { LeadId = x1.Id, Type = LeadActivityType.Note, Body = "x", ActorUserId = m.Own1 }, own1)).Success);
        Assert.Empty(await activity.ListAsync(x1.Id, own1));

        var after = await w.FreshAsync(x1.Id);
        Assert.Equal(w.NewStageId, after.StageId);
        Assert.Equal(m.Outsider, after.OwnerUserId);
        Assert.Equal("Person X1", after.Name);
        Assert.Equal(LeadTemperature.Cold, after.Temperature);
        Assert.Equal(0, after.Score);
        Assert.False(after.IsDeleted);
        Assert.Null(after.AnonymizedAt);
        Assert.StartsWith("01711", after.Phone);
        Assert.Equal("person.x1@example.test", after.Email);
        Assert.Equal(0, await w.Db.LeadActivities.CountAsync(a => a.LeadId == x1.Id && a.Type != LeadActivityType.Created));
    }

    [Fact]
    public async Task Bulk_actions_skip_foreign_ids_instead_of_touching_them()
    {
        using var w = await LT2World.StartAsync();
        var m = await LT2Matrix.BuildAsync(w);
        var own1 = await w.ScopeAsync(m.Own1);
        var pipeline = w.Sp.GetRequiredService<ILeadPipelineService>();

        var result = await pipeline.BulkAsync(
            new LeadBulkRequest(new[] { m.A1.Id, m.X1.Id, m.A2.Id }, LeadBulkAction.ChangeStage, StageId: w.ContactedStageId), own1, m.Own1);
        Assert.Equal(1, result.Succeeded);

        Assert.Equal(w.ContactedStageId, (await w.FreshAsync(m.A1.Id)).StageId);
        Assert.Equal(w.NewStageId, (await w.FreshAsync(m.X1.Id)).StageId);
        Assert.Equal(w.NewStageId, (await w.FreshAsync(m.A2.Id)).StageId);

        var delete = await pipeline.BulkAsync(new LeadBulkRequest(new[] { m.X1.Id, m.A2.Id }, LeadBulkAction.Delete), own1, m.Own1);
        Assert.Equal(0, delete.Succeeded);
        Assert.False((await w.FreshAsync(m.X1.Id)).IsDeleted);
        Assert.False((await w.FreshAsync(m.A2.Id)).IsDeleted);

        var assignAway = await pipeline.BulkAsync(new LeadBulkRequest(new[] { m.X1.Id }, LeadBulkAction.Assign, UserId: m.Own1), own1, m.Own1);
        Assert.Equal(0, assignAway.Succeeded);
        Assert.Equal(m.Outsider, (await w.FreshAsync(m.X1.Id)).OwnerUserId);
    }

    [Fact]
    public async Task Duplicate_candidates_and_manual_merge_never_cross_the_visibility_line()
    {
        using var w = await LT2World.StartAsync();
        var m = await LT2Matrix.BuildAsync(w);
        var own1 = await w.ScopeAsync(m.Own1);
        var dup = w.Sp.GetRequiredService<ILeadDuplicateService>();

        // two open leads that (legacy data) share a phone: the foreign one must not be listed to Own1
        var mine = await w.AddLeadAsync("D1", m.Own1);
        var theirs = await w.AddLeadAsync("D2", m.Outsider, l => { l.Phone = mine.Phone; l.NormalizedPhone = mine.NormalizedPhone; });

        var candidates = await dup.FindCandidatesAsync(mine.Id, own1);
        Assert.DoesNotContain(candidates, c => c.LeadId == theirs.Id);
        Assert.Empty(await dup.FindCandidatesAsync(theirs.Id, own1));

        // merging into or out of a foreign lead is refused in both directions
        Assert.False((await dup.MergeAsync(mine.Id, theirs.Id, own1, m.Own1)).Success);
        Assert.False((await dup.MergeAsync(theirs.Id, mine.Id, own1, m.Own1)).Success);
        Assert.Null((await w.FreshAsync(theirs.Id)).MergedIntoLeadId);
        Assert.Null((await w.FreshAsync(mine.Id)).MergedIntoLeadId);
        Assert.False((await dup.UnmergeAsync(theirs.Id, own1, m.Own1)).Success);
    }

    // ------------------------------------------------------------------------------------------ tasks

    [Fact]
    public async Task Tasks_of_foreign_leads_are_not_listed_readable_or_changeable()
    {
        using var w = await LT2World.StartAsync();
        var m = await LT2Matrix.BuildAsync(w);
        var tasks = w.Sp.GetRequiredService<ILeadTaskService>();
        var own1 = await w.ScopeAsync(m.Own1);

        var tMine = await w.AddTaskAsync(m.A1, m.Own1);
        var tForeign = await w.AddTaskAsync(m.X1, m.Outsider);

        var page = await tasks.SearchAsync(new LeadTaskQuery { PageSize = 100 }, own1);
        Assert.Contains(page.Items, t => t.Id == tMine.Id);
        Assert.DoesNotContain(page.Items, t => t.Id == tForeign.Id);

        var aimed = await tasks.SearchAsync(new LeadTaskQuery { AssignedToUserId = m.Outsider, LeadId = m.X1.Id, PageSize = 100 }, own1);
        Assert.Equal(0, aimed.Total);

        Assert.Null(await tasks.GetAsync(tForeign.Id, own1));
        Assert.Empty(await tasks.ListForLeadAsync(m.X1.Id, own1));

        var input = new LeadTaskInput { LeadId = m.X1.Id, Title = "Mine now", DueAtUtc = DateTime.UtcNow.AddDays(1) };
        Assert.False((await tasks.CreateAsync(input, own1, m.Own1)).Success);
        Assert.False((await tasks.UpdateAsync(tForeign.Id, input, own1, m.Own1)).Success);
        Assert.False((await tasks.CompleteAsync(tForeign.Id, "done", own1, m.Own1)).Success);
        Assert.False((await tasks.CancelAsync(tForeign.Id, own1, m.Own1)).Success);
        Assert.False((await tasks.ReopenAsync(tForeign.Id, own1, m.Own1)).Success);
        Assert.False((await tasks.DeleteAsync(tForeign.Id, own1, m.Own1)).Success);

        var row = await w.Db.LeadTasks.AsNoTracking().FirstAsync(t => t.Id == tForeign.Id);
        Assert.Equal(LeadTaskStatus.Open, row.Status);
        Assert.False(row.IsDeleted);
        Assert.Equal("Call back", row.Title);
        Assert.Equal(m.Outsider, row.AssignedToUserId);
    }

    [Fact]
    public async Task My_day_is_personal_and_cannot_be_read_for_another_user()
    {
        using var w = await LT2World.StartAsync();
        var m = await LT2Matrix.BuildAsync(w);
        var tasks = w.Sp.GetRequiredService<ILeadTaskService>();
        var own1 = await w.ScopeAsync(m.Own1);

        var mine = await w.AddTaskAsync(m.A1, m.Own1);
        var theirs = await w.AddTaskAsync(m.X1, m.Outsider);

        var day = await tasks.GetMyDayAsync(m.Own1, own1);
        Assert.Contains(day.Overdue.Concat(day.Today), t => t.Id == mine.Id);
        Assert.DoesNotContain(day.Overdue.Concat(day.Today).Concat(day.Upcoming), t => t.Id == theirs.Id);

        var spy = await tasks.GetMyDayAsync(m.Outsider, own1);
        Assert.Empty(spy.Overdue);
        Assert.Empty(spy.Today);
        Assert.Empty(spy.Upcoming);
        Assert.Equal(0, spy.StaleLeads);
        Assert.Equal(0, spy.NewUnassignedOrUncontacted);

        var none = await w.ScopeAsync(m.NoLead);
        var empty = await tasks.GetMyDayAsync(m.NoLead, none);
        Assert.Empty(empty.Overdue);
        Assert.Equal(0, (await tasks.SearchAsync(new LeadTaskQuery { PageSize = 100 }, none)).Total);
    }

    [Fact]
    public async Task Tasks_can_only_be_assigned_to_staff_who_may_see_the_lead()
    {
        using var w = await LT2World.StartAsync();
        var m = await LT2Matrix.BuildAsync(w);
        var tasks = w.Sp.GetRequiredService<ILeadTaskService>();
        var own1 = await w.ScopeAsync(m.Own1);

        LeadTaskInput For(string assignee) => new()
        {
            LeadId = m.A1.Id, Title = "Visit", DueAtUtc = DateTime.UtcNow.AddDays(1), AssignedToUserId = assignee
        };

        // a colleague who cannot see the lead, an unrelated user and a user without any lead permission are refused
        Assert.False((await tasks.CreateAsync(For(m.Outsider), own1, m.Own1)).Success);
        Assert.False((await tasks.CreateAsync(For(m.Own2), own1, m.Own1)).Success);
        Assert.False((await tasks.CreateAsync(For(m.NoLead), own1, m.Own1)).Success);
        // somebody who sees every lead is fine
        Assert.True((await tasks.CreateAsync(For(m.All), own1, m.Own1)).Success);
    }

    // ------------------------------------------------------------------------------------------ new unowned lead

    [Fact]
    public async Task A_lead_created_by_a_user_stays_visible_to_that_creator_even_when_reassigned()
    {
        using var w = await LT2World.StartAsync();
        var m = await LT2Matrix.BuildAsync(w);
        var leads = w.Sp.GetRequiredService<ILeadService>();

        // C1 was created by Own1 and is owned by Own2: both see it, nobody else with an own scope does
        Assert.NotNull(await leads.GetAsync(m.C1.Id, await w.ScopeAsync(m.Own1)));
        Assert.NotNull(await leads.GetAsync(m.C1.Id, await w.ScopeAsync(m.Own2)));
        Assert.Null(await leads.GetAsync(m.C1.Id, await w.ScopeAsync(m.Outsider)));
        Assert.Null(await leads.GetAsync(m.C1.Id, await w.ScopeAsync(m.Mate)));
    }
}
