using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Application.Services.Leads;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Infrastructure.Data;

namespace BakkahHolding.Infrastructure.Services.Leads;

/// <summary>
/// Lead assignment (LM4): manual, rule based (first matching active rule by priority, catch-all last), round-robin over a
/// pool or a team (cursor advanced with an optimistic compare-and-set), and optional global round-robin.
/// Only active users who hold leads.view.own and leads.edit (or SuperAdmin) can own leads.
/// </summary>
public sealed class LeadAssignmentService : ILeadAssignmentService
{
    private readonly ApplicationDbContext _db;
    private readonly ILeadSettingsService _settings;
    private readonly ILeadActivityService _activity;
    private readonly ILeadNotificationService _notify;
    private readonly IAuditLogService _audit;
    private readonly ILocalizer _l;

    public LeadAssignmentService(ApplicationDbContext db, ILeadSettingsService settings, ILeadActivityService activity,
        ILeadNotificationService notify, IAuditLogService audit, ILocalizer localizer)
    {
        _db = db;
        _settings = settings;
        _activity = activity;
        _notify = notify;
        _audit = audit;
        _l = localizer;
    }

    // ---------------------------------------------------------------------------------------------
    // Eligible owners
    // ---------------------------------------------------------------------------------------------

    /// <summary>Active users allowed to own leads (id to display name). <paramref name="only"/> narrows the check to given ids.</summary>
    private async Task<Dictionary<string, string>> LoadEligibleAsync(IReadOnlyCollection<string>? only, CancellationToken ct)
    {
        var claimRows = await _db.RoleClaims.AsNoTracking()
            .Where(c => c.ClaimType == RoleNames.PermissionClaimType
                        && (c.ClaimValue == Permissions.Leads.ViewOwn || c.ClaimValue == Permissions.Leads.ViewTeam
                            || c.ClaimValue == Permissions.Leads.ViewAll || c.ClaimValue == Permissions.Leads.Edit))
            .Select(c => new { c.RoleId, c.ClaimValue })
            .ToListAsync(ct);
        var superRoleIds = await _db.Roles.AsNoTracking().Where(r => r.Name == RoleNames.SuperAdmin).Select(r => r.Id).ToListAsync(ct);

        var roleIds = claimRows.Select(c => c.RoleId).Concat(superRoleIds).Distinct().ToList();
        var result = new Dictionary<string, string>();
        if (roleIds.Count == 0) return result;

        var userRoleQuery = _db.UserRoles.AsNoTracking().Where(ur => roleIds.Contains(ur.RoleId));
        if (only != null)
        {
            var onlyList = only.ToList();
            userRoleQuery = userRoleQuery.Where(ur => onlyList.Contains(ur.UserId));
        }
        var userRoles = await userRoleQuery.Select(ur => new { ur.UserId, ur.RoleId }).ToListAsync(ct);

        var perRole = claimRows.GroupBy(c => c.RoleId).ToDictionary(g => g.Key, g => g.Select(x => x.ClaimValue!).ToHashSet());
        var superSet = superRoleIds.ToHashSet();

        var eligibleIds = userRoles.GroupBy(x => x.UserId)
            .Where(g =>
            {
                if (g.Any(x => superSet.Contains(x.RoleId))) return true;
                var keys = new HashSet<string>();
                foreach (var x in g)
                    if (perRole.TryGetValue(x.RoleId, out var set)) keys.UnionWith(set);
                // view.team and view.all include view.own (same rule as the visibility service and the sidebar).
                return (keys.Contains(Permissions.Leads.ViewOwn) || keys.Contains(Permissions.Leads.ViewTeam) || keys.Contains(Permissions.Leads.ViewAll))
                       && keys.Contains(Permissions.Leads.Edit);
            })
            .Select(g => g.Key)
            .ToList();
        if (eligibleIds.Count == 0) return result;

        var users = await _db.Users.AsNoTracking()
            .Where(u => eligibleIds.Contains(u.Id) && u.IsActive)
            .Select(u => new { u.Id, u.FirstName, u.LastName, u.Email, u.UserName })
            .ToListAsync(ct);
        foreach (var u in users)
        {
            var name = $"{u.FirstName} {u.LastName}".Trim();
            if (name.Length == 0) name = u.Email ?? u.UserName ?? u.Id;
            result[u.Id] = name;
        }
        return result;
    }

    private async Task<bool> IsEligibleAsync(string userId, CancellationToken ct) =>
        (await LoadEligibleAsync(new[] { userId }, ct)).ContainsKey(userId);

    public async Task<IReadOnlyList<LeadAssignableUser>> GetAssignableUsersAsync(CancellationToken ct = default)
    {
        var eligible = await LoadEligibleAsync(null, ct);
        if (eligible.Count == 0) return Array.Empty<LeadAssignableUser>();
        var ids = eligible.Keys.ToList();

        var emails = await _db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).Select(u => new { u.Id, u.Email }).ToDictionaryAsync(u => u.Id, u => u.Email, ct);

        var teamRows = await _db.LeadTeamMembers.AsNoTracking()
            .Where(m => ids.Contains(m.UserId) && m.Team != null && m.Team.IsActive)
            .Select(m => new { m.UserId, m.Team!.NameEn, m.Team.NameBn })
            .ToListAsync(ct);
        var lang = _l.Language;
        var teamsByUser = teamRows.GroupBy(t => t.UserId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<string>)g.Select(t => lang == "bn" && !string.IsNullOrWhiteSpace(t.NameBn) ? t.NameBn! : t.NameEn).ToList());

        var open = await _db.Leads.AsNoTracking()
            .Where(l => !l.IsClosed && l.MergedIntoLeadId == null && l.OwnerUserId != null && ids.Contains(l.OwnerUserId))
            .GroupBy(l => l.OwnerUserId!)
            .Select(g => new { UserId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.UserId, x => x.Count, ct);

        return eligible
            .Select(kv => new LeadAssignableUser(kv.Key, kv.Value, emails.GetValueOrDefault(kv.Key),
                teamsByUser.GetValueOrDefault(kv.Key) ?? Array.Empty<string>(), open.GetValueOrDefault(kv.Key)))
            .OrderBy(u => u.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    // ---------------------------------------------------------------------------------------------
    // Manual / automatic assignment
    // ---------------------------------------------------------------------------------------------

    public async Task<LeadResult> AssignAsync(int leadId, string? toUserId, int? teamId, string? reason, LeadScope scope,
        string actorUserId, CancellationToken ct = default)
    {
        var lead = await LeadScopeFilter.Apply(_db.Leads, scope).FirstOrDefaultAsync(l => l.Id == leadId, ct);
        if (lead == null) return LeadResult.Fail("leads.err.notFound");

        toUserId = string.IsNullOrWhiteSpace(toUserId) ? null : toUserId.Trim();
        if (toUserId != null && !await IsEligibleAsync(toUserId, ct)) return LeadResult.Fail("leads.err.assigneeInvalid");

        if (teamId.HasValue && !await _db.LeadTeams.AnyAsync(t => t.Id == teamId.Value && t.IsActive, ct))
            return LeadResult.Fail("leads.comm.err.teamNotFound");

        return await ApplyAsync(lead, toUserId, teamId, "manual", reason, null, actorUserId, ct);
    }

    public async Task<LeadResult> AutoAssignAsync(int leadId, LeadScope scope, string? actorUserId, CancellationToken ct = default)
    {
        var lead = await LeadScopeFilter.Apply(_db.Leads, scope).FirstOrDefaultAsync(l => l.Id == leadId, ct);
        if (lead == null) return LeadResult.Fail("leads.err.notFound");

        var decision = await ResolveAsync(lead, ct);
        if (decision.UserId == null) return LeadResult.Fail("leads.comm.err.noAssignee");

        string? ruleName = null;
        if (decision.RuleId.HasValue)
            ruleName = await _db.LeadAssignmentRules.AsNoTracking().Where(r => r.Id == decision.RuleId.Value).Select(r => r.Name).FirstOrDefaultAsync(ct);

        return await ApplyAsync(lead, decision.UserId, decision.TeamId ?? lead.TeamId, decision.Method, ruleName, decision.RuleId, actorUserId, ct);
    }

    /// <summary>Sets owner / team, writes the Assigned activity in the same save, then notifies and audits.</summary>
    private async Task<LeadResult> ApplyAsync(Lead lead, string? toUserId, int? teamId, string method, string? reason,
        int? ruleId, string? actorUserId, CancellationToken ct)
    {
        var previousOwner = lead.OwnerUserId;
        var previousTeam = lead.TeamId;
        var newTeam = teamId ?? lead.TeamId;
        if (previousOwner == toUserId && previousTeam == newTeam) return LeadResult.Ok(lead.Id);

        string? toName = null;
        if (toUserId != null)
        {
            toName = await _db.Users.AsNoTracking().Where(u => u.Id == toUserId)
                .Select(u => (u.FirstName + " " + u.LastName).Trim()).FirstOrDefaultAsync(ct);
            if (string.IsNullOrWhiteSpace(toName)) toName = await _db.Users.AsNoTracking().Where(u => u.Id == toUserId).Select(u => u.Email ?? u.UserName ?? "").FirstOrDefaultAsync(ct);
        }

        lead.OwnerUserId = toUserId;
        lead.TeamId = newTeam;
        lead.UpdatedAt = DateTime.UtcNow;

        try
        {
            await _activity.AddAsync(new LeadActivityRequest
            {
                LeadId = lead.Id,
                Type = LeadActivityType.Assigned,
                Title = toUserId == null ? _l["leads.comm.unassignedTitle"] : _l.Get("leads.comm.assignedTitle", toName ?? string.Empty),
                Body = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim(),
                DataJson = JsonSerializer.Serialize(new { from = previousOwner, to = toUserId, teamId = newTeam, method, ruleId }),
                ActorUserId = actorUserId,
                IsSystem = actorUserId == null
            }, true, ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return LeadResult.Fail("leads.err.saveConflict");
        }

        if (toUserId != null && toUserId != actorUserId)
        {
            await _notify.NotifyAsync(previousOwner == null ? LeadNotificationKind.NewLeadAssigned : LeadNotificationKind.LeadReassigned,
                lead.Id, new[] { toUserId }, null, ct);
        }
        if (previousOwner != null && previousOwner != toUserId && previousOwner != actorUserId)
        {
            await _notify.NotifyAsync(LeadNotificationKind.LeadReassigned, lead.Id, new[] { previousOwner }, null, ct);
        }

        await _audit.LogAsync("Assign", nameof(Lead), lead.Id.ToString(), $"Lead {lead.ReferenceNo} assigned ({method})");
        return LeadResult.Ok(lead.Id);
    }

    // ---------------------------------------------------------------------------------------------
    // Resolve (rules, round-robin)
    // ---------------------------------------------------------------------------------------------

    public async Task<LeadAssignmentDecision> ResolveAsync(Lead lead, CancellationToken ct = default)
    {
        var rules = await _db.LeadAssignmentRules.AsNoTracking()
            .Include(r => r.Pool)
            .Where(r => r.IsActive)
            .OrderBy(r => r.Priority).ThenBy(r => r.Id)
            .ToListAsync(ct);

        var eligible = await LoadEligibleAsync(null, ct);

        if (rules.Count > 0 && eligible.Count > 0)
        {
            string? propertyText = null;
            if (lead.PropertyId.HasValue)
            {
                var p = await _db.Properties.AsNoTracking().Where(x => x.Id == lead.PropertyId.Value)
                    .Select(x => new { x.City, x.Address }).FirstOrDefaultAsync(ct);
                propertyText = p == null ? null : $"{p.City} {p.Address}";
            }

            // Specific rules first (priority order), catch-all rules (no match fields) last.
            var ordered = rules.Where(r => !IsCatchAll(r)).Concat(rules.Where(IsCatchAll));
            foreach (var rule in ordered)
            {
                if (!Matches(rule, lead, propertyText)) continue;
                var decision = await TryRuleAsync(rule, eligible, ct);
                if (decision != null) return decision;
            }
        }

        var settings = await _settings.GetAsync(ct);
        if (settings.RoundRobinEnabled && eligible.Count > 0)
        {
            var order = eligible.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList();
            var lastOwner = await _db.Leads.AsNoTracking().Where(l => l.OwnerUserId != null)
                .OrderByDescending(l => l.Id).Select(l => l.OwnerUserId).FirstOrDefaultAsync(ct);
            var idx = lastOwner == null ? -1 : order.IndexOf(lastOwner);
            return new LeadAssignmentDecision(order[(idx + 1) % order.Count], null, null, "roundRobinGlobal");
        }

        return new LeadAssignmentDecision(null, null, null, "none");
    }

    private static bool IsCatchAll(LeadAssignmentRule r) =>
        r.MatchSourceId == null && r.MatchPropertyId == null && r.MatchProjectId == null && r.MatchServiceItemId == null
        && r.MatchInterestType == null && string.IsNullOrWhiteSpace(r.MatchAreaContains);

    private static bool Matches(LeadAssignmentRule r, Lead lead, string? propertyText)
    {
        if (r.MatchSourceId.HasValue && r.MatchSourceId != lead.SourceId) return false;
        if (r.MatchPropertyId.HasValue && r.MatchPropertyId != lead.PropertyId) return false;
        if (r.MatchProjectId.HasValue && r.MatchProjectId != lead.ProjectId) return false;
        if (r.MatchServiceItemId.HasValue && r.MatchServiceItemId != lead.ServiceItemId) return false;
        if (r.MatchInterestType.HasValue && r.MatchInterestType != lead.InterestType) return false;
        if (!string.IsNullOrWhiteSpace(r.MatchAreaContains))
        {
            var needle = r.MatchAreaContains.Trim();
            var hit = (lead.PreferredArea?.Contains(needle, StringComparison.OrdinalIgnoreCase) ?? false)
                      || (propertyText?.Contains(needle, StringComparison.OrdinalIgnoreCase) ?? false);
            if (!hit) return false;
        }
        return true;
    }

    private async Task<LeadAssignmentDecision?> TryRuleAsync(LeadAssignmentRule rule, Dictionary<string, string> eligible, CancellationToken ct)
    {
        switch (rule.Strategy)
        {
            case LeadAssignmentStrategy.SpecificUser:
                if (rule.AssignToUserId != null && eligible.ContainsKey(rule.AssignToUserId))
                    return new LeadAssignmentDecision(rule.AssignToUserId, rule.TeamId, rule.Id, "rule");
                return null;

            case LeadAssignmentStrategy.RoundRobinPool:
            {
                var pool = rule.Pool.Where(p => p.IsActive && eligible.ContainsKey(p.UserId))
                    .OrderBy(p => p.SortOrder).ThenBy(p => p.Id).Select(p => p.UserId).ToList();
                var pick = await PickRoundRobinAsync(rule, pool, ct);
                return pick == null ? null : new LeadAssignmentDecision(pick, rule.TeamId, rule.Id, "roundRobinPool");
            }

            case LeadAssignmentStrategy.RoundRobinTeam:
            {
                if (!rule.TeamId.HasValue) return null;
                var teamId = rule.TeamId.Value;
                if (!await _db.LeadTeams.AnyAsync(t => t.Id == teamId && t.IsActive, ct)) return null;
                var members = (await _db.LeadTeamMembers.AsNoTracking().Where(m => m.TeamId == teamId)
                        .OrderBy(m => m.CreatedAt).ThenBy(m => m.UserId).Select(m => m.UserId).ToListAsync(ct))
                    .Where(eligible.ContainsKey).ToList();
                var pick = await PickRoundRobinAsync(rule, members, ct);
                return pick == null ? null : new LeadAssignmentDecision(pick, teamId, rule.Id, "roundRobinTeam");
            }

            default:
                return null;
        }
    }

    /// <summary>Next user after the last assignee; the cursor moves with a compare-and-set so two simultaneous leads never get the same turn.</summary>
    private async Task<string?> PickRoundRobinAsync(LeadAssignmentRule rule, IReadOnlyList<string> ordered, CancellationToken ct)
    {
        if (ordered.Count == 0) return null;
        var current = rule;
        string pick = ordered[0];
        for (var attempt = 0; attempt < 4; attempt++)
        {
            var n = ordered.Count;
            int next;
            if (current.LastAssignedUserId == null) next = 0;
            else
            {
                var idx = -1;
                for (var i = 0; i < n; i++) if (ordered[i] == current.LastAssignedUserId) { idx = i; break; }
                next = idx >= 0 ? (idx + 1) % n : Math.Max(0, current.RoundRobinCursor) % n;
            }
            pick = ordered[next];
            if (await TryAdvanceAsync(current, next, pick, ct)) return pick;

            var fresh = await _db.LeadAssignmentRules.AsNoTracking().FirstOrDefaultAsync(r => r.Id == rule.Id, ct);
            if (fresh == null) break;
            current = fresh;
        }
        return pick;
    }

    private async Task<bool> TryAdvanceAsync(LeadAssignmentRule current, int nextIndex, string pick, CancellationToken ct)
    {
        var id = current.Id;
        var oldCursor = current.RoundRobinCursor;
        var oldLast = current.LastAssignedUserId;

        if (_db.Database.IsRelational())
        {
            // Targeted update: does not flush other pending changes of the shared context (a lead being created by the caller).
            var rows = await _db.LeadAssignmentRules
                .Where(r => r.Id == id && r.RoundRobinCursor == oldCursor && r.LastAssignedUserId == oldLast)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(r => r.RoundRobinCursor, nextIndex)
                    .SetProperty(r => r.LastAssignedUserId, pick), ct);
            return rows == 1;
        }

        var tracked = await _db.LeadAssignmentRules.FirstOrDefaultAsync(r => r.Id == id, ct);
        if (tracked == null || tracked.RoundRobinCursor != oldCursor || tracked.LastAssignedUserId != oldLast) return false;
        tracked.RoundRobinCursor = nextIndex;
        tracked.LastAssignedUserId = pick;
        await _db.SaveChangesAsync(ct);
        return true;
    }

    // ---------------------------------------------------------------------------------------------
    // Rules CRUD
    // ---------------------------------------------------------------------------------------------

    public async Task<IReadOnlyList<LeadAssignmentRule>> GetRulesAsync(CancellationToken ct = default) =>
        await _db.LeadAssignmentRules.AsNoTracking().Include(r => r.Pool).Include(r => r.Team)
            .OrderBy(r => r.Priority).ThenBy(r => r.Id).ToListAsync(ct);

    public async Task<LeadAssignmentRule?> GetRuleAsync(int id, CancellationToken ct = default) =>
        await _db.LeadAssignmentRules.AsNoTracking().Include(r => r.Pool).Include(r => r.Team).FirstOrDefaultAsync(r => r.Id == id, ct);

    public async Task<LeadResult> SaveRuleAsync(LeadAssignmentRule rule, IReadOnlyList<string> poolUserIds, string actorUserId, CancellationToken ct = default)
    {
        var name = LeadEmailHtml.SingleLine(rule.Name, 150);
        if (name.Length == 0) return LeadResult.Fail("leads.comm.err.ruleNameRequired");

        var pool = poolUserIds.Where(u => !string.IsNullOrWhiteSpace(u)).Select(u => u.Trim()).Distinct().ToList();
        var assignTo = string.IsNullOrWhiteSpace(rule.AssignToUserId) ? null : rule.AssignToUserId.Trim();

        switch (rule.Strategy)
        {
            case LeadAssignmentStrategy.SpecificUser:
                if (assignTo == null) return LeadResult.Fail("leads.comm.err.userRequired");
                if (!await IsEligibleAsync(assignTo, ct)) return LeadResult.Fail("leads.err.assigneeInvalid");
                pool.Clear();
                break;
            case LeadAssignmentStrategy.RoundRobinPool:
            {
                if (pool.Count == 0) return LeadResult.Fail("leads.comm.err.poolEmpty");
                var ok = await LoadEligibleAsync(pool, ct);
                if (pool.Any(u => !ok.ContainsKey(u))) return LeadResult.Fail("leads.err.assigneeInvalid");
                assignTo = null;
                break;
            }
            case LeadAssignmentStrategy.RoundRobinTeam:
                if (!rule.TeamId.HasValue) return LeadResult.Fail("leads.comm.err.teamRequired");
                pool.Clear();
                assignTo = null;
                break;
            default:
                return LeadResult.Fail("leads.comm.err.ruleNameRequired");
        }

        if (rule.TeamId.HasValue && !await _db.LeadTeams.AnyAsync(t => t.Id == rule.TeamId.Value && t.IsActive, ct))
            return LeadResult.Fail("leads.comm.err.teamNotFound");
        if (rule.MatchSourceId.HasValue && !await _db.LeadSources.AnyAsync(s => s.Id == rule.MatchSourceId.Value, ct))
            return LeadResult.Fail("leads.comm.err.matchInvalid");
        if (rule.MatchPropertyId.HasValue && !await _db.Properties.AnyAsync(p => p.Id == rule.MatchPropertyId.Value, ct))
            return LeadResult.Fail("leads.comm.err.matchInvalid");
        if (rule.MatchProjectId.HasValue && !await _db.Projects.AnyAsync(p => p.Id == rule.MatchProjectId.Value, ct))
            return LeadResult.Fail("leads.comm.err.matchInvalid");
        if (rule.MatchServiceItemId.HasValue && !await _db.ServiceItems.AnyAsync(s => s.Id == rule.MatchServiceItemId.Value, ct))
            return LeadResult.Fail("leads.comm.err.matchInvalid");

        var area = LeadEmailHtml.SingleLine(rule.MatchAreaContains, 200);
        var priority = Math.Clamp(rule.Priority, 0, 100000);

        LeadAssignmentRule entity;
        var isNew = rule.Id == 0;
        if (isNew)
        {
            entity = new LeadAssignmentRule();
            _db.LeadAssignmentRules.Add(entity);
        }
        else
        {
            var existing = await _db.LeadAssignmentRules.Include(r => r.Pool).FirstOrDefaultAsync(r => r.Id == rule.Id, ct);
            if (existing == null) return LeadResult.Fail("leads.comm.err.ruleNotFound");
            entity = existing;
        }

        var strategyChanged = !isNew && (entity.Strategy != rule.Strategy || entity.TeamId != rule.TeamId);

        entity.Name = name;
        entity.Priority = priority;
        entity.IsActive = rule.IsActive;
        entity.MatchSourceId = rule.MatchSourceId;
        entity.MatchPropertyId = rule.MatchPropertyId;
        entity.MatchProjectId = rule.MatchProjectId;
        entity.MatchServiceItemId = rule.MatchServiceItemId;
        entity.MatchInterestType = rule.MatchInterestType;
        entity.MatchAreaContains = area.Length == 0 ? null : area;
        entity.Strategy = rule.Strategy;
        entity.AssignToUserId = assignTo;
        entity.TeamId = rule.TeamId;
        if (strategyChanged)
        {
            entity.RoundRobinCursor = 0;
            entity.LastAssignedUserId = null;
        }

        // Replace the pool by diff (the unique (RuleId, UserId) index must never see a delete and insert of the same user).
        var order = 0;
        foreach (var userId in pool)
        {
            var member = entity.Pool.FirstOrDefault(p => p.UserId == userId);
            if (member == null) entity.Pool.Add(new LeadAssignmentPoolMember { UserId = userId, SortOrder = order, IsActive = true });
            else { member.SortOrder = order; member.IsActive = true; }
            order++;
        }
        foreach (var gone in entity.Pool.Where(p => !pool.Contains(p.UserId)).ToList())
        {
            _db.LeadAssignmentPoolMembers.Remove(gone);
        }

        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return LeadResult.Fail("leads.err.saveConflict");
        }

        await _audit.LogAsync(isNew ? "Create" : "Update", nameof(LeadAssignmentRule), entity.Id.ToString(), $"Lead assignment rule '{name}' saved");
        return LeadResult.Ok();
    }

    public async Task<LeadResult> DeleteRuleAsync(int id, string actorUserId, CancellationToken ct = default)
    {
        var rule = await _db.LeadAssignmentRules.FirstOrDefaultAsync(r => r.Id == id, ct);
        if (rule == null) return LeadResult.Fail("leads.comm.err.ruleNotFound");
        rule.IsDeleted = true;
        rule.IsActive = false;
        rule.DeletedAt = DateTime.UtcNow;
        rule.DeletedBy = actorUserId;
        await _db.SaveChangesAsync(ct);
        await _audit.LogAsync("Delete", nameof(LeadAssignmentRule), id.ToString(), $"Lead assignment rule '{rule.Name}' deleted");
        return LeadResult.Ok();
    }

    // ---------------------------------------------------------------------------------------------
    // Teams CRUD
    // ---------------------------------------------------------------------------------------------

    public async Task<IReadOnlyList<LeadTeam>> GetTeamsAsync(CancellationToken ct = default) =>
        await _db.LeadTeams.AsNoTracking().Include(t => t.Members).OrderBy(t => t.NameEn).ToListAsync(ct);

    public async Task<LeadTeam?> GetTeamAsync(int id, CancellationToken ct = default) =>
        await _db.LeadTeams.AsNoTracking().Include(t => t.Members).FirstOrDefaultAsync(t => t.Id == id, ct);

    public async Task<LeadResult> SaveTeamAsync(LeadTeam team, IReadOnlyList<string> memberUserIds, string actorUserId, CancellationToken ct = default)
    {
        var nameEn = LeadEmailHtml.SingleLine(team.NameEn, 100);
        if (nameEn.Length == 0) return LeadResult.Fail("leads.comm.err.teamNameRequired");
        var nameBn = LeadEmailHtml.SingleLine(team.NameBn, 100);

        var manager = string.IsNullOrWhiteSpace(team.ManagerUserId) ? null : team.ManagerUserId.Trim();
        var members = memberUserIds.Where(u => !string.IsNullOrWhiteSpace(u)).Select(u => u.Trim()).Distinct().ToList();

        var check = members.ToList();
        if (manager != null) check.Add(manager);
        if (check.Count > 0)
        {
            var found = await _db.Users.AsNoTracking().Where(u => check.Contains(u.Id) && u.IsActive).Select(u => u.Id).ToListAsync(ct);
            if (members.Any(m => !found.Contains(m))) return LeadResult.Fail("leads.comm.err.memberInvalid");
            if (manager != null && !found.Contains(manager)) return LeadResult.Fail("leads.comm.err.managerInvalid");
        }

        LeadTeam entity;
        var isNew = team.Id == 0;
        if (isNew)
        {
            entity = new LeadTeam();
            _db.LeadTeams.Add(entity);
        }
        else
        {
            var existing = await _db.LeadTeams.Include(t => t.Members).FirstOrDefaultAsync(t => t.Id == team.Id, ct);
            if (existing == null) return LeadResult.Fail("leads.comm.err.teamNotFound");
            entity = existing;
        }

        entity.NameEn = nameEn;
        entity.NameBn = nameBn.Length == 0 ? null : nameBn;
        entity.ManagerUserId = manager;
        entity.IsActive = team.IsActive;

        foreach (var userId in members)
        {
            if (entity.Members.All(m => m.UserId != userId)) entity.Members.Add(new LeadTeamMember { UserId = userId });
        }
        foreach (var gone in entity.Members.Where(m => !members.Contains(m.UserId)).ToList())
        {
            _db.LeadTeamMembers.Remove(gone);
        }

        await _db.SaveChangesAsync(ct);
        await _audit.LogAsync(isNew ? "Create" : "Update", nameof(LeadTeam), entity.Id.ToString(), $"Lead team '{nameEn}' saved");
        return LeadResult.Ok();
    }

    public async Task<LeadResult> DeleteTeamAsync(int id, string actorUserId, CancellationToken ct = default)
    {
        var team = await _db.LeadTeams.FirstOrDefaultAsync(t => t.Id == id, ct);
        if (team == null) return LeadResult.Fail("leads.comm.err.teamNotFound");
        if (await _db.LeadAssignmentRules.AnyAsync(r => r.TeamId == id, ct)) return LeadResult.Fail("leads.comm.err.teamInUse");

        team.IsDeleted = true;
        team.IsActive = false;
        team.DeletedAt = DateTime.UtcNow;
        team.DeletedBy = actorUserId;
        await _db.SaveChangesAsync(ct);
        await _audit.LogAsync("Delete", nameof(LeadTeam), id.ToString(), $"Lead team '{team.NameEn}' deleted");
        return LeadResult.Ok();
    }
}
