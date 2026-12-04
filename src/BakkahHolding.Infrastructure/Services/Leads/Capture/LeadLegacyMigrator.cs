using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Infrastructure.Data;

namespace BakkahHolding.Infrastructure.Services.Leads.Capture;

/// <summary>
/// Idempotent import of the historical Consults and Contacts (with their reply threads) into leads. Every row goes through
/// ILeadService.CreateOrMergeAsync, so people who wrote several times become ONE lead. A row counts as done when a lead carries its
/// LegacyConsultId / LegacyContactId (unique index) or a timeline row carries its marker (rows that were merged into another lead).
/// Safe to run on every start: a second run changes nothing. Notifications and auto-assignment are suppressed (history is not news).
/// </summary>
public sealed class LeadLegacyMigrator : ILeadLegacyMigrator
{
    private const int BatchSize = 100;
    private static readonly TimeSpan LiveCaptureMargin = TimeSpan.FromMinutes(10);

    private readonly ApplicationDbContext _db;
    private readonly ILeadService _leads;
    private readonly ILeadActivityService _activities;
    private readonly ILogger<LeadLegacyMigrator> _log;

    public LeadLegacyMigrator(ApplicationDbContext db, ILeadService leads, ILeadActivityService activities, ILogger<LeadLegacyMigrator> log)
    {
        _db = db;
        _leads = leads;
        _activities = activities;
        _log = log;
    }

    public async Task<LeadLegacyMigrationResult> MigrateAsync(CancellationToken ct = default)
    {
        // Without a pipeline there is nowhere to put a lead; the next start tries again.
        if (!await _db.LeadStages.AnyAsync(s => s.IsActive && s.Type == LeadStageType.Open, ct) || !await _db.LeadSources.AnyAsync(ct))
            return new LeadLegacyMigrationResult(0, 0, 0, 0);

        int consults = 0, contacts = 0, merged = 0, skipped = 0;

        // Rows younger than this belong to the live capture (the form saves the row first and creates the lead right after);
        // importing them here could add a second "duplicate submission" for the same message.
        var cutoff = DateTime.UtcNow - LiveCaptureMargin;

        // ---- Consults
        var lastId = 0;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            _db.ChangeTracker.Clear();
            var batch = await _db.Consults.AsNoTracking().Where(c => !c.IsDeleted && c.Id > lastId).OrderBy(c => c.Id).Take(BatchSize).ToListAsync(ct);
            if (batch.Count == 0) break;
            lastId = batch[^1].Id;

            var ids = batch.Select(c => c.Id).ToList();
            var doneLead = (await _db.Leads.IgnoreQueryFilters().Where(l => l.LegacyConsultId != null && ids.Contains(l.LegacyConsultId.Value))
                .Select(l => new { Id = l.LegacyConsultId!.Value, LeadId = l.Id }).ToListAsync(ct)).ToDictionary(x => x.Id, x => x.LeadId);
            var markers = ids.Select(LeadMarkers.Consult).ToList();
            var doneMarkerLead = (await _db.LeadActivities.Where(a => a.MessageId != null && markers.Contains(a.MessageId))
                .Select(a => new { a.MessageId, a.LeadId }).ToListAsync(ct)).GroupBy(x => x.MessageId!).ToDictionary(g => g.Key, g => g.First().LeadId);
            var repliedMarkers = ids.Select(RepliedMarker).ToList();
            var repliedDone = (await _db.LeadActivities.Where(a => a.MessageId != null && repliedMarkers.Contains(a.MessageId))
                .Select(a => a.MessageId!).ToListAsync(ct)).ToHashSet();

            foreach (var c in batch)
            {
                try
                {
                    int? leadId = null;
                    if (doneLead.TryGetValue(c.Id, out var l1)) leadId = l1;
                    else if (doneMarkerLead.TryGetValue(LeadMarkers.Consult(c.Id), out var l2)) leadId = l2;

                    if (leadId == null)
                    {
                        if (c.CreatedAt >= cutoff) continue;
                        var result = await _leads.CreateOrMergeAsync(new LeadSubmission
                        {
                            Name = c.Name,
                            Email = c.Email,
                            Phone = c.Phone,
                            Message = c.Content,
                            SourceCode = LeadSourceCodes.LegacyConsult,
                            FormKey = "consult",
                            InterestType = c.ProjectId.HasValue ? LeadInterestType.Project : c.PropertyId.HasValue ? LeadInterestType.Unknown : LeadInterestType.Consultation,
                            PropertyId = c.PropertyId,
                            ProjectId = c.ProjectId,
                            IpAddress = c.IpAddress,
                            LegacyConsultId = c.Id,
                            SubmittedAtUtc = c.CreatedAt,
                            SuppressNotifications = true,
                            SkipAutoAssign = true,
                            AllowNoContact = true
                        }, ct);

                        if (result.Outcome == LeadSubmitOutcome.Rejected) { skipped++; continue; }
                        if (result.WasDuplicate) merged++; else consults++;
                        leadId = result.LeadId;
                    }

                    // The "replied" note is its own idempotent step: a stop between the lead and the note is repaired on the next run.
                    if (c.Status == ConsultStatus.Replied && leadId.HasValue && !repliedDone.Contains(RepliedMarker(c.Id)))
                    {
                        await _activities.AddAsync(new LeadActivityRequest
                        {
                            LeadId = leadId.Value, Type = LeadActivityType.Note, Title = "Marked as replied in the old inbox",
                            MessageId = RepliedMarker(c.Id), IsSystem = true, OccurredAtUtc = c.UpdatedAt ?? c.CreatedAt
                        }, true, ct);
                        // A replied inquiry has been answered: it must not start an open first-response clock.
                        var repliedLead = await _db.Leads.FirstOrDefaultAsync(x => x.Id == leadId.Value, ct);
                        if (repliedLead != null && repliedLead.FirstResponseAt == null && !repliedLead.IsClosed)
                        {
                            repliedLead.FirstResponseAt = c.UpdatedAt ?? c.CreatedAt;
                            repliedLead.SlaDueAt = null;
                            await _db.SaveChangesAsync(ct);
                        }
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    skipped++;
                    _db.ChangeTracker.Clear();
                    _log.LogWarning("Legacy consult {Id} not migrated: {Type}", c.Id, ex.GetType().Name);
                }
            }
        }

        // ---- Contacts (with replies; the admin who answered becomes the first responder)
        lastId = 0;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            _db.ChangeTracker.Clear();
            var batch = await _db.Contacts.AsNoTracking().Include(c => c.Replies).Where(c => !c.IsDeleted && c.Id > lastId)
                .OrderBy(c => c.Id).Take(BatchSize).ToListAsync(ct);
            if (batch.Count == 0) break;
            lastId = batch[^1].Id;

            var ids = batch.Select(c => c.Id).ToList();
            var doneLead = (await _db.Leads.IgnoreQueryFilters().Where(l => l.LegacyContactId != null && ids.Contains(l.LegacyContactId.Value))
                .Select(l => new { Id = l.LegacyContactId!.Value, LeadId = l.Id }).ToListAsync(ct)).ToDictionary(x => x.Id, x => x.LeadId);
            var markers = ids.Select(LeadMarkers.Contact).ToList();
            var doneMarkerLead = (await _db.LeadActivities.Where(a => a.MessageId != null && markers.Contains(a.MessageId))
                .Select(a => new { a.MessageId, a.LeadId }).ToListAsync(ct)).GroupBy(x => x.MessageId!).ToDictionary(g => g.Key, g => g.First().LeadId);

            // Contact.AgentId is an Agent profile; the lead owner is the user account linked to it.
            var agentIds = batch.Where(c => c.AgentId.HasValue).Select(c => c.AgentId!.Value).Distinct().ToList();
            var ownerByAgent = agentIds.Count == 0
                ? new Dictionary<int, string>()
                : (await _db.Users.AsNoTracking().Where(u => u.IsActive && u.AgentProfileId != null && agentIds.Contains(u.AgentProfileId.Value))
                    .Select(u => new { AgentId = u.AgentProfileId!.Value, u.Id }).ToListAsync(ct))
                    .GroupBy(x => x.AgentId).ToDictionary(g => g.Key, g => g.First().Id);

            // Reply markers that already exist (replies are imported idempotently on EVERY run, also for contacts that are done).
            var replyMarkers = batch.SelectMany(c => c.Replies.Where(r => !r.IsDeleted)).Select(ReplyMarker).Distinct().ToList();
            var existingReplies = replyMarkers.Count == 0
                ? new HashSet<string>()
                : (await _db.LeadActivities.Where(a => a.MessageId != null && replyMarkers.Contains(a.MessageId)).Select(a => a.MessageId!).ToListAsync(ct)).ToHashSet();

            foreach (var c in batch)
            {
                try
                {
                    int? leadId = null;
                    if (doneLead.TryGetValue(c.Id, out var l1)) leadId = l1;
                    else if (doneMarkerLead.TryGetValue(LeadMarkers.Contact(c.Id), out var l2)) leadId = l2;

                    if (leadId == null)
                    {
                        if (c.CreatedAt >= cutoff) continue;
                        var text = string.IsNullOrWhiteSpace(c.Subject) ? c.Message : c.Subject + "\n" + c.Message;
                        var owner = c.AgentId.HasValue && ownerByAgent.TryGetValue(c.AgentId.Value, out var o) ? o : null;

                        var result = await _leads.CreateOrMergeAsync(new LeadSubmission
                        {
                            Name = c.Name,
                            Email = c.Email,
                            Phone = c.Phone,
                            Message = text,
                            SourceCode = LeadSourceCodes.LegacyContact,
                            FormKey = "contact",
                            InterestType = c.PropertyId.HasValue ? LeadInterestType.Unknown : LeadInterestType.General,
                            PropertyId = c.PropertyId,
                            LegacyContactId = c.Id,
                            SubmittedAtUtc = c.CreatedAt,
                            OwnerUserId = owner,
                            SuppressNotifications = true,
                            SkipAutoAssign = true,
                            AllowNoContact = true
                        }, ct);

                        if (result.Outcome == LeadSubmitOutcome.Rejected) { skipped++; continue; }
                        if (result.WasDuplicate) merged++; else contacts++;
                        leadId = result.LeadId;
                    }

                    // An anonymized lead is never given its reply history back (the erased message ids would make them look new).
                    // A lead merged away is followed to its primary; a deleted lead is skipped (it would only throw "not found" on every start).
                    if (leadId.HasValue)
                    {
                        for (var hop = 0; hop < 5 && leadId.HasValue; hop++)
                        {
                            var cur = leadId.Value;
                            var row = await _db.Leads.IgnoreQueryFilters().AsNoTracking().Where(x => x.Id == cur)
                                .Select(x => new { x.MergedIntoLeadId, x.IsDeleted, x.AnonymizedAt }).FirstOrDefaultAsync(ct);
                            if (row == null || row.IsDeleted || row.AnonymizedAt != null) { leadId = null; break; }
                            if (row.MergedIntoLeadId == null) break;
                            leadId = row.MergedIntoLeadId;
                        }
                    }
                    if (leadId.HasValue) await ImportRepliesAsync(leadId.Value, c, existingReplies, ct);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    skipped++;
                    _db.ChangeTracker.Clear();
                    _log.LogWarning("Legacy contact {Id} not migrated: {Type}", c.Id, ex.GetType().Name);
                }
            }
        }

        if (consults + contacts + merged + skipped > 0)
            _log.LogInformation("Legacy lead migration: {Consults} consults, {Contacts} contacts, {Merged} merged into existing leads, {Skipped} skipped",
                consults, contacts, merged, skipped);
        return new LeadLegacyMigrationResult(consults, contacts, merged, skipped);
    }

    private static string RepliedMarker(int consultId) => LeadMarkers.Consult(consultId) + ":replied";

    /// <summary>The email Message-ID, or a deterministic marker so a reply without one is never imported twice.</summary>
    private static string ReplyMarker(ContactReply r) => LeadMarkers.Cut(r.EmailMessageId, 300) ?? "legacy-reply:" + r.Id;

    private async Task ImportRepliesAsync(int leadId, Contact contact, HashSet<string> existing, CancellationToken ct)
    {
        foreach (var r in contact.Replies.Where(x => !x.IsDeleted).OrderBy(x => x.MessageDate))
        {
            var messageId = ReplyMarker(r);
            if (existing.Contains(messageId)) continue;

            await _activities.AddAsync(new LeadActivityRequest
            {
                LeadId = leadId,
                Type = r.IsIncoming ? LeadActivityType.EmailInbound : LeadActivityType.Email,
                Direction = r.IsIncoming ? LeadActivityDirection.Inbound : LeadActivityDirection.Outbound,
                Title = LeadMarkers.Cut(r.Subject, 300),
                Body = LeadMarkers.Cut(r.Message, 4000),
                MessageId = messageId,
                // An admin reply is a person answering (stops the first-response clock); incoming mail is recorded as system.
                ActorUserId = r.IsIncoming ? null : r.RepliedByUserId,
                ActorName = r.IsIncoming ? LeadMarkers.Cut(r.FromName, 200) : null,
                IsSystem = r.IsIncoming || string.IsNullOrEmpty(r.RepliedByUserId),
                OccurredAtUtc = r.MessageDate
            }, true, ct);
            existing.Add(messageId);
        }
    }
}
