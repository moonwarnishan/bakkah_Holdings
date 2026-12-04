using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Infrastructure.Data;

namespace BakkahHolding.Infrastructure.Services.Leads;

/// <summary>
/// LM3: first-response SLA (breach, then escalation) and stale-lead alerts. Everything is driven by ILeadSettingsService and
/// is OFF at 0. Idempotent: each stage is claimed by writing its *At column BEFORE notifying, so a crash or a second
/// instance never notifies twice (the job lock already keeps instances apart). One lead failing never stops the batch.
/// </summary>
public sealed class LeadSlaService : ILeadSlaService
{
    private const int BatchSize = 200;
    private const int MaxBatchesPerRun = 5;

    private readonly ApplicationDbContext _db;
    private readonly ILeadSettingsService _settings;
    private readonly ILeadActivityService _activities;
    private readonly ILeadNotificationService _notifications;
    private readonly ILogger<LeadSlaService> _log;

    /// <summary>Leads whose claim failed or was released in the current run: not queried again in the same pass (retried next run).</summary>
    private readonly HashSet<int> _skip = new();

    public LeadSlaService(
        ApplicationDbContext db, ILeadSettingsService settings, ILeadActivityService activities,
        ILeadNotificationService notifications, ILogger<LeadSlaService> log)
    {
        _db = db;
        _settings = settings;
        _activities = activities;
        _notifications = notifications;
        _log = log;
    }

    public async Task<DateTime?> ComputeSlaDueAsync(DateTime fromUtc, CancellationToken ct = default)
    {
        var s = await _settings.GetAsync(ct);
        return s.SlaMinutes > 0 ? fromUtc.AddMinutes(s.SlaMinutes) : null;
    }

    // ------------------------------------------------------------------------------------------ SLA

    public async Task<int> ProcessSlaAsync(DateTime nowUtc, CancellationToken ct = default)
    {
        var s = await _settings.GetAsync(ct);
        if (s.SlaMinutes <= 0) return 0;
        _skip.Clear();

        var acted = 0;

        // 0. The SLA was switched on (or the lead predates it): open, never-answered leads without a clock get one now.
        //    A fresh clock (never a clock in the past) so enabling the SLA does not flood everybody with breach alerts.
        await StartMissingClocksAsync(s.SlaMinutes, nowUtc, ct);

        // 1. Breach: past SlaDueAt, nobody has responded, not yet notified.
        for (var batch = 0; batch < MaxBatchesPerRun; batch++)
        {
            var skipIds = _skip.ToList();
            var leads = await OpenLeads()
                .Where(l => l.FirstResponseAt == null && l.SlaDueAt != null && l.SlaDueAt <= nowUtc && l.SlaBreachedNotifiedAt == null && !skipIds.Contains(l.Id))
                .OrderBy(l => l.SlaDueAt).Take(BatchSize).ToListAsync(ct);
            if (leads.Count == 0) break;

            foreach (var lead in leads)
            {
                ct.ThrowIfCancellationRequested();
                if (await ClaimAsync(lead, l => l.SlaBreachedNotifiedAt = nowUtc, ct))
                {
                    var delivered = true;
                    await TryActAsync(lead.Id, async () =>
                    {
                        delivered = await _notifications.TryNotifyAsync(LeadNotificationKind.SlaBreach, lead.Id, null, null, ct);
                        if (!delivered) return;
                        await _activities.AddAsync(new LeadActivityRequest
                        {
                            LeadId = lead.Id,
                            Type = LeadActivityType.SlaBreached,
                            IsSystem = true,
                            OccurredAtUtc = nowUtc,
                            DataJson = JsonSerializer.Serialize(new { slaMinutes = s.SlaMinutes })
                        }, true, ct);
                    });
                    if (!delivered) { await ReleaseAsync(lead.Id, l => l.SlaBreachedNotifiedAt = null, ct); continue; }
                    acted++;
                }
            }
            if (leads.Count < BatchSize) break;
        }

        // 2. Escalation: breached for SlaEscalationMinutes and still no response.
        if (s.SlaEscalationMinutes > 0)
        {
            var escalationDelay = s.SlaEscalationMinutes;
        for (var batch = 0; batch < MaxBatchesPerRun; batch++)
            {
                var skipIds = _skip.ToList();
                var leads = await OpenLeads()
                    .Where(l => l.FirstResponseAt == null && l.SlaDueAt != null && l.SlaBreachedNotifiedAt != null && l.SlaEscalatedAt == null && !skipIds.Contains(l.Id)
                        && l.SlaDueAt.Value.AddMinutes(escalationDelay) <= nowUtc)
                    .OrderBy(l => l.SlaDueAt).Take(BatchSize).ToListAsync(ct);
                if (leads.Count == 0) break;

                foreach (var lead in leads)
                {
                    ct.ThrowIfCancellationRequested();
                    var target = await ResolveEscalationTargetAsync(lead, s, ct);
                    // No target: do NOT claim (the escalation must not be lost when a manager / escalation user appears later);
                    // the lead is only skipped for the rest of this run so it does not fill the batch.
                    if (target == null) { _skip.Add(lead.Id); continue; }
                    if (!await ClaimAsync(lead, l => l.SlaEscalatedAt = nowUtc, ct)) continue;
                    {
                        var delivered = true;
                        await TryActAsync(lead.Id, async () =>
                        {
                            delivered = await _notifications.TryNotifyAsync(LeadNotificationKind.SlaEscalation, lead.Id, new[] { target }, null, ct);
                            if (!delivered) return;
                            await _activities.AddAsync(new LeadActivityRequest
                            {
                                LeadId = lead.Id,
                                Type = LeadActivityType.Escalated,
                                IsSystem = true,
                                OccurredAtUtc = nowUtc,
                                DataJson = JsonSerializer.Serialize(new { toUserId = target })
                            }, true, ct);
                        });
                        if (!delivered) { await ReleaseAsync(lead.Id, l => l.SlaEscalatedAt = null, ct); continue; }
                        acted++;
                    }
                }
                if (leads.Count < BatchSize) break;
            }
        }

        return acted;
    }

    // ------------------------------------------------------------------------------------------ stale

    public async Task<int> ProcessStaleAsync(DateTime nowUtc, CancellationToken ct = default)
    {
        var s = await _settings.GetAsync(ct);
        if (s.StaleDays <= 0) return 0;
        _skip.Clear();

        // Activity resumed after the alert: re-arm it (a later quiet period alerts again).
        var rearm = await OpenLeads()
            .Where(l => l.StaleNotifiedAt != null && l.LastActivityAt > l.StaleNotifiedAt)
            .OrderBy(l => l.Id)
            .Take(BatchSize * MaxBatchesPerRun).ToListAsync(ct);
        if (rearm.Count > 0)
        {
            foreach (var lead in rearm) lead.StaleNotifiedAt = null;
            try { await _db.SaveChangesAsync(ct); }
            catch (Exception ex) when (ex is DbUpdateException)
            {
                // Somebody changed a lead meanwhile (or one row failed): retry on the next run; the alert loop below still runs.
                if (ex is not DbUpdateConcurrencyException) _log.LogWarning("Stale re-arm failed: {Type}", ex.GetType().Name);
                foreach (var lead in rearm) _db.Entry(lead).State = EntityState.Detached;
            }
        }

        var cutoff = nowUtc.AddDays(-s.StaleDays);
        var acted = 0;
        for (var batch = 0; batch < MaxBatchesPerRun; batch++)
        {
            var skipIds = _skip.ToList();
            var leads = await OpenLeads()
                .Where(l => l.StaleNotifiedAt == null && l.LastActivityAt <= cutoff && !skipIds.Contains(l.Id))
                .OrderBy(l => l.LastActivityAt).Take(BatchSize).ToListAsync(ct);
            if (leads.Count == 0) break;

            foreach (var lead in leads)
            {
                ct.ThrowIfCancellationRequested();
                if (await ClaimAsync(lead, l => l.StaleNotifiedAt = nowUtc, ct))
                {
                    var delivered = true;
                    await TryActAsync(lead.Id, async () =>
                    {
                        delivered = await _notifications.TryNotifyAsync(LeadNotificationKind.StaleLead, lead.Id, null, null, ct);
                        if (!delivered) return;
                        await _activities.AddAsync(new LeadActivityRequest
                        {
                            LeadId = lead.Id,
                            Type = LeadActivityType.StaleAlert,
                            IsSystem = true,
                            OccurredAtUtc = nowUtc,
                            DataJson = JsonSerializer.Serialize(new { staleDays = s.StaleDays })
                        }, true, ct);
                    });
                    if (!delivered) { await ReleaseAsync(lead.Id, l => l.StaleNotifiedAt = null, ct); continue; }
                    acted++;
                }
            }
            if (leads.Count < BatchSize) break;
        }
        return acted;
    }

    // ------------------------------------------------------------------------------------------ helpers

    /// <summary>Open, live, not merged away, not anonymized (leads that no longer represent a person are never chased).</summary>
    private IQueryable<Lead> OpenLeads() =>
        _db.Leads.Where(l => !l.IsClosed && l.MergedIntoLeadId == null && l.AnonymizedAt == null);

    /// <summary>Writes the "done" marker first. False when the lead changed concurrently (retried next run).</summary>
    private async Task<bool> ClaimAsync(Lead lead, Action<Lead> mark, CancellationToken ct)
    {
        try
        {
            mark(lead);
            await _db.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            _skip.Add(lead.Id);
            _db.Entry(lead).State = EntityState.Detached;
            return false;
        }
        catch (DbUpdateException ex)
        {
            _skip.Add(lead.Id);
            _db.Entry(lead).State = EntityState.Detached;
            _log.LogWarning("Lead SLA claim failed for lead {LeadId}: {Type}", lead.Id, ex.GetType().Name);
            return false;
        }
    }

    private async Task TryActAsync(int leadId, Func<Task> act)
    {
        try { await act(); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogWarning("Lead SLA follow-up failed for lead {LeadId}: {Type}", leadId, ex.GetType().Name);
            // A half-added timeline row must not poison the next save of the batch.
            foreach (var e in _db.ChangeTracker.Entries<LeadActivity>().Where(e => e.State == EntityState.Added).ToList())
                e.State = EntityState.Detached;
        }
    }

    /// <summary>Gives the claim back (fresh load, conditional on nobody having changed it) so the alert is retried on the next run.</summary>
    private async Task ReleaseAsync(int leadId, Action<Lead> unmark, CancellationToken ct)
    {
        try
        {
            _skip.Add(leadId);
            var fresh = await _db.Leads.FirstOrDefaultAsync(l => l.Id == leadId, ct);
            if (fresh == null) return;
            unmark(fresh);
            await _db.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (ex is DbUpdateException)
        {
            _log.LogWarning("Lead SLA release failed for lead {LeadId}: {Type}", leadId, ex.GetType().Name);
            foreach (var e in _db.ChangeTracker.Entries<Lead>().Where(e => e.Entity.Id == leadId).ToList()) e.State = EntityState.Detached;
        }
    }

    private async Task StartMissingClocksAsync(int slaMinutes, DateTime nowUtc, CancellationToken ct)
    {
        // Only recent live leads get a clock: legacy imports, CSV imports and the old backlog are never chased as if they were new.
        var recentCutoff = nowUtc.AddHours(-24);
        try
        {
        for (var batch = 0; batch < MaxBatchesPerRun; batch++)
            {
                var leads = await OpenLeads()
                    .Where(l => l.FirstResponseAt == null && l.SlaDueAt == null && l.SlaBreachedNotifiedAt == null
                        && l.ImportBatchId == null && l.LegacyConsultId == null && l.LegacyContactId == null && l.CreatedAt >= recentCutoff)
                    .OrderBy(l => l.Id).Take(BatchSize).ToListAsync(ct);
                if (leads.Count == 0) return;
                foreach (var l in leads)
                {
                    var due = l.CreatedAt.AddMinutes(slaMinutes);
                    l.SlaDueAt = due > nowUtc ? due : nowUtc.AddMinutes(slaMinutes);
                }
                await _db.SaveChangesAsync(ct);
                if (leads.Count < BatchSize) return;
            }
        }
        catch (Exception ex) when (ex is DbUpdateException)
        {
            _log.LogWarning("Starting SLA clocks failed: {Type}", ex.GetType().Name);
            foreach (var e in _db.ChangeTracker.Entries<Lead>().Where(e => e.State == EntityState.Modified).ToList()) e.State = EntityState.Detached;
        }
    }

    /// <summary>Team manager of the lead's team, else the configured escalation user (must be an active user), else nobody.</summary>
    private async Task<string?> ResolveEscalationTargetAsync(Lead lead, LeadSettingsModel s, CancellationToken ct)
    {
        string? candidate = null;
        if (lead.TeamId != null)
        {
            candidate = await _db.LeadTeams.AsNoTracking()
                .Where(t => t.Id == lead.TeamId && t.IsActive).Select(t => t.ManagerUserId).FirstOrDefaultAsync(ct);
        }
        if (string.IsNullOrWhiteSpace(candidate)) candidate = s.EscalationUserId;
        if (string.IsNullOrWhiteSpace(candidate)) return null;

        var id = candidate;
        var active = await _db.Users.AsNoTracking().AnyAsync(u => u.Id == id && u.IsActive, ct);
        return active ? id : null;
    }
}
