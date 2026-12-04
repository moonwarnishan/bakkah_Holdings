using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Application.Services.Leads;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Infrastructure.Data;

namespace BakkahHolding.Infrastructure.Services.Leads.Capture;

/// <summary>
/// ILeadService (LM1): the ONLY way a lead is created. Duplicates are merged automatically (phone OR email, Bangladesh aware keys),
/// closed leads are reopened or linked inside / outside the reopen window, and the filtered unique indexes + a transaction + one
/// retry make a concurrent double submit safe. Collaborators owned by other modules (assignment, SLA, scoring, notifications)
/// are resolved lazily and tolerated when absent; their failures never lose a submission.
/// </summary>
public sealed class LeadService : ILeadService
{
    /// <summary>Public re-submissions raise the score at most this many times per lead.</summary>
    private const int MaxDuplicateBumps = 3;

    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private readonly ApplicationDbContext _db;
    private readonly ILeadSettingsService _settings;
    private readonly ILeadActivityService _activities;
    private readonly LeadDuplicateService _duplicates;
    private readonly IAuditLogService _audit;
    private readonly IServiceProvider _sp;
    private readonly ILogger<LeadService> _log;

    public LeadService(ApplicationDbContext db, ILeadSettingsService settings, ILeadActivityService activities,
        LeadDuplicateService duplicates, IAuditLogService audit, IServiceProvider sp, ILogger<LeadService> log)
    {
        _db = db;
        _settings = settings;
        _activities = activities;
        _duplicates = duplicates;
        _audit = audit;
        _sp = sp;
        _log = log;
    }

    // ================================================================== create or merge

    private sealed record Prepared(LeadSubmission Sub, string? PhoneKey, string? EmailKey, LeadSettingsModel Settings);

    private sealed record PostInfo(int LeadId, bool Created, bool Merged, string? OwnerUserId, string DisplayName, bool Suppress);

    public async Task<LeadSubmitResult> CreateOrMergeAsync(LeadSubmission submission, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(submission);

        var phoneKey = LeadNormalizer.NormalizePhone(submission.Phone);
        var emailKey = LeadNormalizer.NormalizeEmail(submission.Email);
        if (phoneKey == null && emailKey == null && !submission.AllowNoContact) return LeadSubmitResult.Rejected("leads.err.noContact");

        var settings = await _settings.GetAsync(ct);
        var prepared = new Prepared(submission, phoneKey, emailKey, settings);

        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return await ExecuteOnceAsync(prepared, ct);
            }
            catch (DbUpdateException ex) when (attempt < 3)
            {
                // Most likely the unique index of an open lead hit by a concurrent submission: re-run, which now finds and merges it.
                _log.LogInformation("Lead submit retried after {Type}", ex.GetType().Name);
                _db.ChangeTracker.Clear();
            }
            catch (DbUpdateException ex)
            {
                _log.LogWarning("Lead submit failed after retry: {Type}", ex.GetType().Name);
                _db.ChangeTracker.Clear();
                return LeadSubmitResult.Rejected("leads.err.saveConflict");
            }
        }
    }

    private async Task<LeadSubmitResult> ExecuteOnceAsync(Prepared p, CancellationToken ct)
    {
        PostInfo? post = null;
        var strategy = _db.Database.CreateExecutionStrategy();
        var result = await strategy.ExecuteAsync(async () =>
        {
            _db.ChangeTracker.Clear();
            post = null;
            await using var tx = _db.Database.IsRelational() ? await _db.Database.BeginTransactionAsync(ct) : null;
            // Submissions that share a phone or email key are serialized by transaction-scoped application locks (one per key,
            // always taken in the same order so two submissions cannot deadlock). Racing visitors merge into one lead (and counters
            // such as DuplicateCount are never lost) while unrelated submissions do not wait for each other. Released on commit/rollback.
            if (tx != null && _db.Database.IsSqlServer())
            {
                foreach (var resource in LockResources(p))
                    await _db.Database.ExecuteSqlRawAsync(
                        "DECLARE @r int; EXEC @r = sp_getapplock @Resource = {0}, @LockMode = N'Exclusive', @LockOwner = N'Transaction', @LockTimeout = 30000; IF @r < 0 THROW 51000, 'lead submit lock timeout', 1;",
                        new object[] { resource }, ct);
            }
            PostInfo? info = null;
            var res = await CoreAsync(p, i => info = i, ct);
            if (tx != null) await tx.CommitAsync(ct);
            post = info;
            return res;
        });

        if (post != null) await AfterCommitAsync(post, p, result, ct);
        return result;
    }

    private static IEnumerable<string> LockResources(Prepared p)
    {
        var keys = new List<string>();
        if (p.PhoneKey != null) keys.Add("p:" + p.PhoneKey);
        if (p.EmailKey != null) keys.Add("e:" + p.EmailKey);
        keys.Sort(StringComparer.Ordinal);
        foreach (var k in keys)
            yield return "bakkah-lead-" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(k)))[..40];
    }

    private async Task<LeadSubmitResult> CoreAsync(Prepared p, Action<PostInfo> report, CancellationToken ct)
    {
        var sub = p.Sub;
        var now = sub.SubmittedAtUtc ?? DateTime.UtcNow;
        // A historical row (legacy migration, old import) must never reopen a closed lead; the window is judged against the real clock.
        var liveSubmission = sub.SubmittedAtUtc == null || (DateTime.UtcNow - sub.SubmittedAtUtc.Value) < TimeSpan.FromMinutes(10);

        var source = await _db.LeadSources.FirstOrDefaultAsync(s => s.Code == sub.SourceCode && s.IsActive, ct)
            ?? await _db.LeadSources.FirstOrDefaultAsync(s => s.Code == LeadSourceCodes.Manual, ct);
        if (source == null) return LeadSubmitResult.Rejected("leads.capture.err.noSource");

        // Foreign keys from the outside world are verified (a bad id must not break the insert).
        // A public submission (no staff actor, no import / legacy row) may only point at what a visitor can see: active + verified
        // properties, active projects, active service items. Anything else is dropped silently (no draft titles, no enumeration).
        var trusted = sub.ActorUserId != null || sub.ImportBatchId != null || sub.LegacyConsultId != null || sub.LegacyContactId != null;
        var propertyId = sub.PropertyId is > 0 && await _db.Properties.AnyAsync(x => x.Id == sub.PropertyId && (trusted || (x.IsActive && x.IsVerified)), ct) ? sub.PropertyId : null;
        var projectId = sub.ProjectId is > 0 && await _db.Projects.AnyAsync(x => x.Id == sub.ProjectId && (trusted || x.IsActive), ct) ? sub.ProjectId : null;
        var serviceId = sub.ServiceItemId is > 0 && await _db.ServiceItems.AnyAsync(x => x.Id == sub.ServiceItemId && (trusted || (x.IsActive && x.Category!.IsActive)), ct) ? sub.ServiceItemId : null;
        var interest = sub.InterestType;
        if (interest == LeadInterestType.Unknown)
        {
            if (propertyId != null)
            {
                var rent = await _db.Properties.Where(x => x.Id == propertyId).Select(x => x.RentAmount).FirstOrDefaultAsync(ct);
                interest = rent is > 0 ? LeadInterestType.RentProperty : LeadInterestType.BuyProperty;
            }
            else if (projectId != null) interest = LeadInterestType.Project;
            else if (serviceId != null) interest = LeadInterestType.Service;
        }
        var resolved = new Resolved(source, propertyId, projectId, serviceId, interest);

        // 1. open lead (phone OR email) -> merge
        var opens = await _duplicates.FindOpenMatchesAsync(p.PhoneKey, p.EmailKey, null, ct);
        if (opens.Count > 0)
            return await MergeIntoAsync(opens[0], opens.Skip(1).FirstOrDefault(), false, p, resolved, now, report, ct);

        // 2. closed lead: inside the window merge (Lost reopens), outside create a new linked lead
        var closed = await _duplicates.FindClosedMatchAsync(p.PhoneKey, p.EmailKey, null, DateTime.UtcNow, p.Settings.ReopenWindowDays, ct);
        if (closed != null && closed.InsideReopenWindow && liveSubmission)
        {
            // A Lost lead is reopened; a Won (converted) lead stays as history and the returning customer gets a NEW linked open
            // lead, so the new interest appears on the board, in my-day and in the SLA monitor.
            var closedType = await _db.LeadStages.Where(st => st.Id == closed.Lead.StageId).Select(st => (LeadStageType?)st.Type).FirstOrDefaultAsync(ct);
            if (closedType == LeadStageType.Lost)
                return await MergeIntoAsync(closed.Lead, null, true, p, resolved, now, report, ct);
        }

        // 3. create
        return await CreateAsync(closed?.Lead, p, resolved, now, report, ct);
    }

    private sealed record Resolved(LeadSource Source, int? PropertyId, int? ProjectId, int? ServiceItemId, LeadInterestType Interest);

    private async Task<DateTime?> ComputeSlaAsync(DateTime now, CancellationToken ct)
    {
        var sla = _sp.GetService<ILeadSlaService>();
        if (sla == null) return null;
        try { return await sla.ComputeSlaDueAsync(now, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException) { _log.LogWarning("SLA compute failed: {Type}", ex.GetType().Name); return null; }
    }

    /// <summary>
    /// The submitting account id is linked to a lead only when the account's OWN confirmed email or phone equals the
    /// lead key the submission matched on. Anything else is unverified and stays null (LinkUserAccountAsync links later).
    /// </summary>
    private async Task<string?> VerifiedUserIdAsync(string? userId, string? phoneKey, string? emailKey, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(userId)) return null;
        var user = await _db.Users.AsNoTracking().Where(u => u.Id == userId)
            .Select(u => new { u.IsActive, u.Email, u.EmailConfirmed, u.PhoneNumber, u.PhoneNumberConfirmed }).FirstOrDefaultAsync(ct);
        if (user is not { IsActive: true }) return null;
        if (emailKey != null && user.EmailConfirmed && LeadNormalizer.NormalizeEmail(user.Email) == emailKey) return userId;
        if (phoneKey != null && user.PhoneNumberConfirmed && LeadNormalizer.NormalizePhone(user.PhoneNumber) == phoneKey) return userId;
        return null;
    }

    private async Task<LeadStage?> DefaultStageAsync(CancellationToken ct) =>
        await _db.LeadStages.Where(s => s.IsActive && s.Type == LeadStageType.Open && s.IsDefault).OrderBy(s => s.SortOrder).FirstOrDefaultAsync(ct)
        ?? await _db.LeadStages.Where(s => s.IsActive && s.Type == LeadStageType.Open).OrderBy(s => s.SortOrder).FirstOrDefaultAsync(ct);

    // ------------------------------------------------------------------ merge

    private async Task<LeadSubmitResult> MergeIntoAsync(Lead lead, Lead? alsoMatching, bool closedMatch, Prepared p, Resolved r,
        DateTime now, Action<PostInfo> report, CancellationToken ct)
    {
        var sub = p.Sub;
        var outcome = LeadSubmitOutcome.MergedIntoOpen;

        if (closedMatch)
        {
            var stageType = await _db.LeadStages.Where(s => s.Id == lead.StageId).Select(s => (LeadStageType?)s.Type).FirstOrDefaultAsync(ct);
            if (stageType == LeadStageType.Lost)
            {
                // Reopening puts the lead back under the open-key unique indexes: if another open lead now holds one of its OTHER keys,
                // join that lead instead (nothing is lost and the index is never violated).
                var clash = await _duplicates.FindOpenMatchesAsync(lead.NormalizedPhone, lead.NormalizedEmail, lead.Id, ct);
                if (clash.Count > 0) return await MergeIntoAsync(clash[0], null, false, p, r, now, report, ct);
                var def = await DefaultStageAsync(ct);
                if (def == null) return LeadSubmitResult.Rejected("leads.capture.err.noStage");
                var fromStage = lead.StageId;
                lead.StageId = def.Id;
                lead.IsClosed = false;
                lead.ClosedAt = null;
                lead.LostReasonId = null;
                lead.LostNote = null;
                lead.StageEnteredAt = now;
                // The re-engagement starts a fresh first-response clock.
                lead.FirstResponseAt = null;
                lead.SlaBreachedNotifiedAt = null;
                lead.SlaEscalatedAt = null;
                lead.StaleNotifiedAt = null;
                lead.SlaDueAt = await ComputeSlaAsync(now, ct);
                outcome = LeadSubmitOutcome.MergedAndReopened;
                await _activities.AddAsync(new LeadActivityRequest
                {
                    LeadId = lead.Id, Type = LeadActivityType.Reopened, Title = "Reopened by a new submission",
                    FromStageId = fromStage, ToStageId = def.Id, ActorUserId = sub.ActorUserId,
                    IsSystem = sub.ActorUserId == null, OccurredAtUtc = now
                }, false, ct);
            }
            else outcome = LeadSubmitOutcome.MergedIntoClosed;
        }

        // Newer non-empty details fill empty fields; they never overwrite what is there. Contact keys (phone / email) and the
        // account link of an existing lead are NEVER taken from an unverified submission: whoever knows one key could otherwise
        // bind a victim's lead to their own email or account. The submitted values stay in the source history and the timeline row.
        var name = LeadMarkers.Clean(sub.Name, 200);
        if (string.IsNullOrWhiteSpace(lead.Name) && name != null) lead.Name = name;

        // A phone learned from a merge goes where the matcher looks (the canonical alternate phone, also searched by FindOpenMatches). The primary
        // keys and the account link are never replaced by an unverified submission.
        if (p.PhoneKey != null && p.PhoneKey != lead.NormalizedPhone && string.IsNullOrEmpty(lead.AlternatePhone))
            lead.AlternatePhone = "+" + p.PhoneKey;

        // Interest is updated to the latest specific interest (that is what the person wants now); history keeps the older ones.
        if (r.Interest is not (LeadInterestType.Unknown or LeadInterestType.Newsletter))
        {
            lead.InterestType = r.Interest;
            if (r.PropertyId != null) lead.PropertyId = r.PropertyId;
            if (r.ProjectId != null) lead.ProjectId = r.ProjectId;
            if (r.ServiceItemId != null) lead.ServiceItemId = r.ServiceItemId;
        }
        else if (lead.InterestType == LeadInterestType.Unknown) lead.InterestType = r.Interest;
        lead.BudgetMin ??= sub.BudgetMin;
        lead.BudgetMax ??= sub.BudgetMax;
        lead.PreferredArea ??= LeadMarkers.Clean(sub.PreferredArea, 200);
        if (lead.Timeline == LeadTimeline.Unknown) lead.Timeline = sub.Timeline;
        lead.ReferredBy ??= LeadMarkers.Clean(sub.ReferredBy, 200);
        lead.Message ??= LeadMarkers.Clean(sub.Message, 4000);
        lead.UserId ??= await VerifiedUserIdAsync(sub.UserId, p.PhoneKey, p.EmailKey, ct);
        lead.DuplicateCount++;

        var message = LeadMarkers.Clean(sub.Message, 4000);
        AddHistory(lead.Id, r, sub, message, now, false);
        AddConsents(lead, sub, now);

        await _activities.AddAsync(new LeadActivityRequest
        {
            LeadId = lead.Id,
            Type = LeadActivityType.DuplicateMerged,
            Title = "Duplicate submission merged",
            Body = message,
            DataJson = SubmittedJson(sub, p, r, message),
            MessageId = LegacyMarker(sub),
            ActorUserId = sub.ActorUserId,
            IsSystem = sub.ActorUserId == null,
            OccurredAtUtc = now
        }, false, ct);

        // A submission carrying the phone of one open lead and the email of another proves they are one person: hint once (no reference of
        // the other lead is written here, it could belong to somebody the viewer may not see; the scoped duplicates panel lists candidates).
        if (alsoMatching != null)
        {
            var hint = "\"suggestMergeLeadId\":" + alsoMatching.Id + "}";
            var already = await _db.LeadActivities.AnyAsync(a => a.LeadId == lead.Id && a.Type == LeadActivityType.Note && a.IsSystem
                && a.DataJson != null && a.DataJson.Contains(hint), ct);
            if (!already)
                await _activities.AddAsync(new LeadActivityRequest
                {
                    LeadId = lead.Id,
                    Type = LeadActivityType.Note,
                    Title = "Possible duplicate: another open lead matches the other contact detail",
                    DataJson = JsonSerializer.Serialize(new { suggestMergeLeadId = alsoMatching.Id }, Json),
                    IsSystem = true,
                    OccurredAtUtc = now
                }, false, ct);
        }

        await _db.SaveChangesAsync(ct);

        report(new PostInfo(lead.Id, false, true, lead.OwnerUserId, lead.Name, sub.SuppressNotifications));
        return new LeadSubmitResult(outcome, lead.Id, lead.ReferenceNo);
    }

    // ------------------------------------------------------------------ create

    private async Task<LeadSubmitResult> CreateAsync(Lead? previous, Prepared p, Resolved r, DateTime now, Action<PostInfo> report, CancellationToken ct)
    {
        var sub = p.Sub;
        var stage = await DefaultStageAsync(ct);
        if (stage == null) return LeadSubmitResult.Rejected("leads.capture.err.noStage");

        var message = LeadMarkers.Clean(sub.Message, 4000);
        var lead = new Lead
        {
            ReferenceNo = "LD-TMP-" + Guid.NewGuid().ToString("N")[..20],
            Name = LeadMarkers.Clean(sub.Name, 200) ?? FallbackName(sub, p),
            Phone = LeadMarkers.Cut(LeadMarkers.Clean(sub.Phone, 40), 40),
            Email = p.EmailKey != null || sub.AllowNoContact ? LeadMarkers.Cut(LeadMarkers.Clean(sub.Email, 256), 256) : null,
            NormalizedPhone = p.PhoneKey,
            NormalizedEmail = p.EmailKey,
            PreferredLanguage = (sub.PreferredLanguage ?? "en").StartsWith("bn", StringComparison.OrdinalIgnoreCase) ? "bn" : "en",
            SourceId = r.Source.Id,
            SourceDetail = LeadMarkers.Clean(sub.SourceDetail, 200),
            FormKey = LeadMarkers.Clean(sub.FormKey, 100),
            UtmSource = LeadMarkers.Clean(sub.UtmSource, 200),
            UtmMedium = LeadMarkers.Clean(sub.UtmMedium, 200),
            UtmCampaign = LeadMarkers.Clean(sub.UtmCampaign, 200),
            UtmTerm = LeadMarkers.Clean(sub.UtmTerm, 200),
            UtmContent = LeadMarkers.Clean(sub.UtmContent, 200),
            CampaignId = sub.CampaignId,
            LandingPage = LeadMarkers.Clean(sub.LandingPage, 1000),
            Referrer = LeadMarkers.Clean(sub.Referrer, 1000),
            ReferredBy = LeadMarkers.Clean(sub.ReferredBy, 200),
            IpAddress = LeadMarkers.Cut(LeadMarkers.Clean(sub.IpAddress, 45), 45),
            UserAgent = LeadMarkers.Cut(LeadMarkers.Clean(sub.UserAgent, 400), 400),
            ImportBatchId = LeadMarkers.Cut(LeadMarkers.Clean(sub.ImportBatchId, 64), 64),
            InterestType = r.Interest,
            PropertyId = r.PropertyId,
            ProjectId = r.ProjectId,
            ServiceItemId = r.ServiceItemId,
            BudgetMin = sub.BudgetMin,
            BudgetMax = sub.BudgetMax,
            PreferredArea = LeadMarkers.Clean(sub.PreferredArea, 200),
            Timeline = sub.Timeline,
            Message = message,
            CreatedByUserId = string.IsNullOrEmpty(sub.ActorUserId) ? null : sub.ActorUserId,
            StageId = stage.Id,
            StageEnteredAt = now,
            CreatedAt = now,
            LastActivityAt = now,
            PreviousLeadId = previous?.Id,
            UserId = await VerifiedUserIdAsync(sub.UserId, p.PhoneKey, p.EmailKey, ct),
            ConsentGiven = sub.ConsentGiven,
            ConsentAt = sub.ConsentGiven ? now : null,
            LegacyConsultId = sub.LegacyConsultId,
            LegacyContactId = sub.LegacyContactId
        };

        // Owner: explicit, else the assignment engine (rules, round-robin). A failing engine leaves the lead unassigned.
        if (!string.IsNullOrEmpty(sub.OwnerUserId)) lead.OwnerUserId = sub.OwnerUserId;
        else if (!sub.SkipAutoAssign && p.Settings.AutoAssignOnCreate)
        {
            var assign = _sp.GetService<ILeadAssignmentService>();
            if (assign != null)
            {
                try
                {
                    var decision = await assign.ResolveAsync(lead, ct);
                    lead.OwnerUserId = string.IsNullOrEmpty(decision.UserId) ? null : decision.UserId;
                    lead.TeamId = decision.TeamId;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _log.LogWarning("Lead auto assignment failed: {Type}", ex.GetType().Name);
                }
            }
        }

        // SLA clock: only for live submissions (historic rows must not start with a breached SLA).
        var live = sub.SubmittedAtUtc == null || (DateTime.UtcNow - sub.SubmittedAtUtc.Value) < TimeSpan.FromMinutes(10);
        if (live)
        {
            var sla = _sp.GetService<ILeadSlaService>();
            if (sla != null)
            {
                lead.SlaDueAt = await ComputeSlaAsync(now, ct);
            }
        }

        _db.Leads.Add(lead);
        await _db.SaveChangesAsync(ct); // a concurrent duplicate fails HERE on the filtered unique index; the caller retries as a merge

        lead.ReferenceNo = $"LD-{now.Year}-{lead.Id:D6}";

        AddHistory(lead.Id, r, sub, message, now, true);
        AddConsents(lead, sub, now);

        await _activities.AddAsync(new LeadActivityRequest
        {
            LeadId = lead.Id,
            Type = LeadActivityType.Created,
            Title = previous != null ? "Returning lead, linked to " + previous.ReferenceNo : "Lead created",
            Body = message,
            DataJson = SubmittedJson(sub, p, r, message),
            MessageId = LegacyMarker(sub),
            ActorUserId = sub.ActorUserId,
            IsSystem = sub.ActorUserId == null,
            OccurredAtUtc = now
        }, false, ct);

        await _db.SaveChangesAsync(ct);

        report(new PostInfo(lead.Id, true, false, lead.OwnerUserId, lead.Name, sub.SuppressNotifications));
        return new LeadSubmitResult(previous != null ? LeadSubmitOutcome.CreatedLinkedToPrevious : LeadSubmitOutcome.Created, lead.Id, lead.ReferenceNo);
    }

    private static string FallbackName(LeadSubmission sub, Prepared p)
    {
        var e = LeadMarkers.Clean(sub.Email, 256);
        if (e != null && e.Contains('@')) return LeadMarkers.Cut(e[..e.IndexOf('@')], 100)!;
        return p.PhoneKey != null ? "+" + p.PhoneKey : "Unknown";
    }

    private void AddHistory(int leadId, Resolved r, LeadSubmission sub, string? message, DateTime now, bool initial)
    {
        _db.LeadSourceHistories.Add(new LeadSourceHistory
        {
            LeadId = leadId,
            SourceId = r.Source.Id,
            FormKey = LeadMarkers.Clean(sub.FormKey, 100),
            IsInitial = initial,
            InterestType = r.Interest,
            PropertyId = r.PropertyId,
            ProjectId = r.ProjectId,
            ServiceItemId = r.ServiceItemId,
            UtmSource = LeadMarkers.Clean(sub.UtmSource, 200),
            UtmMedium = LeadMarkers.Clean(sub.UtmMedium, 200),
            UtmCampaign = LeadMarkers.Clean(sub.UtmCampaign, 200),
            LandingPage = LeadMarkers.Clean(sub.LandingPage, 1000),
            Referrer = LeadMarkers.Clean(sub.Referrer, 1000),
            Message = message,
            SubmittedJson = JsonSerializer.Serialize(new
            {
                name = LeadMarkers.Clean(sub.Name, 200),
                phone = LeadMarkers.Clean(sub.Phone, 40),
                email = LeadMarkers.Clean(sub.Email, 256),
                form = sub.FormKey,
                v = 1
            }, Json),
            SubmittedAt = now
        });
    }

    private void AddConsents(Lead lead, LeadSubmission sub, DateTime now)
    {
        if (!sub.ConsentGiven) return;
        var text = LeadMarkers.Clean(sub.ConsentText, 2000) ?? "Consent given";
        _db.LeadConsents.Add(new LeadConsent
        {
            LeadId = lead.Id,
            Purpose = LeadConsentPurpose.Contact,
            ConsentText = text,
            TextVersion = LeadMarkers.Cut(sub.ConsentTextVersion, 20),
            Language = (sub.PreferredLanguage ?? "en").StartsWith("bn", StringComparison.OrdinalIgnoreCase) ? "bn" : "en",
            FormKey = LeadMarkers.Clean(sub.FormKey, 100),
            IpAddress = LeadMarkers.Cut(LeadMarkers.Clean(sub.IpAddress, 45), 45),
            UserAgent = LeadMarkers.Cut(LeadMarkers.Clean(sub.UserAgent, 400), 400),
            GivenAt = now
        });
        if (sub.MarketingConsent)
        {
            _db.LeadConsents.Add(new LeadConsent
            {
                LeadId = lead.Id,
                Purpose = LeadConsentPurpose.Marketing,
                ConsentText = "I also agree to receive news and offers.",
                TextVersion = LeadMarkers.Cut(sub.ConsentTextVersion, 20),
                Language = (sub.PreferredLanguage ?? "en").StartsWith("bn", StringComparison.OrdinalIgnoreCase) ? "bn" : "en",
                FormKey = LeadMarkers.Clean(sub.FormKey, 100),
                IpAddress = LeadMarkers.Cut(LeadMarkers.Clean(sub.IpAddress, 45), 45),
                UserAgent = LeadMarkers.Cut(LeadMarkers.Clean(sub.UserAgent, 400), 400),
                GivenAt = now
            });
        }
        if (!lead.ConsentGiven) { lead.ConsentGiven = true; lead.ConsentAt = now; }
    }

    private static string? LegacyMarker(LeadSubmission sub) =>
        sub.LegacyContactId.HasValue ? LeadMarkers.Contact(sub.LegacyContactId.Value)
        : sub.LegacyConsultId.HasValue ? LeadMarkers.Consult(sub.LegacyConsultId.Value) : null;

    private static string SubmittedJson(LeadSubmission sub, Prepared p, Resolved r, string? message) =>
        JsonSerializer.Serialize(new
        {
            name = LeadMarkers.Clean(sub.Name, 200),
            phone = LeadMarkers.Clean(sub.Phone, 40),
            email = LeadMarkers.Clean(sub.Email, 256),
            message,
            source = r.Source.Code,
            form = sub.FormKey,
            interest = r.Interest.ToString(),
            propertyId = r.PropertyId,
            projectId = r.ProjectId,
            serviceItemId = r.ServiceItemId,
            budgetMin = sub.BudgetMin,
            budgetMax = sub.BudgetMax,
            area = LeadMarkers.Clean(sub.PreferredArea, 200),
            utmCampaign = LeadMarkers.Clean(sub.UtmCampaign, 200),
            matchedPhone = p.PhoneKey != null,
            matchedEmail = p.EmailKey != null
        }, Json);

    /// <summary>Scoring, duplicate score bump and notifications run after the commit; none of them may fail the submission.</summary>
    private async Task AfterCommitAsync(PostInfo post, Prepared p, LeadSubmitResult result, CancellationToken ct)
    {
        try
        {
            var scoring = _sp.GetService<ILeadScoringService>();
            if (scoring != null)
                await scoring.ScoreAsync(post.LeadId, post.Created ? LeadScoreTrigger.Created : LeadScoreTrigger.DuplicateSubmission, ct);

            if (post.Merged && p.Settings.DuplicateScoreBump > 0)
            {
                var lead = await _db.Leads.FirstOrDefaultAsync(l => l.Id == post.LeadId, ct);
                // Capped: repeating a public post can never push a lead past a few bumps (nor to Hot on its own).
                if (lead != null && !lead.ScoreIsManual && lead.DuplicateCount <= MaxDuplicateBumps)
                {
                    lead.Score = Math.Clamp(lead.Score + p.Settings.DuplicateScoreBump, 0, 100);
                    var temp = lead.Score >= p.Settings.HotScoreThreshold ? LeadTemperature.Hot
                        : lead.Score >= p.Settings.WarmScoreThreshold ? LeadTemperature.Warm : LeadTemperature.Cold;
                    if (temp > lead.Temperature) lead.Temperature = temp;
                    await _db.SaveChangesAsync(ct);
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogWarning("Lead scoring after submit failed: {Type}", ex.GetType().Name);
            _db.ChangeTracker.Clear();
        }

        if (post.Suppress) return;
        var notify = _sp.GetService<ILeadNotificationService>();
        if (notify == null) return;
        try
        {
            if (post.Merged)
            {
                // One merge notice per lead per hour (one unassigned notice per day): a repeat submitter cannot flood anyone.
                var window = post.OwnerUserId != null ? TimeSpan.FromHours(1) : TimeSpan.FromHours(24);
                var since = DateTime.UtcNow - window;
                var recent = await _db.LeadActivities.AsNoTracking()
                    .CountAsync(a => a.LeadId == post.LeadId && a.Type == LeadActivityType.DuplicateMerged && a.CreatedAt >= since, ct);
                if (recent <= 1)
                {
                    var kind = post.OwnerUserId != null ? LeadNotificationKind.DuplicateMerged : LeadNotificationKind.UnassignedLead;
                    await notify.NotifyAsync(kind, post.LeadId, null, post.DisplayName, ct);
                }
            }
            else if (post.OwnerUserId != null)
            {
                if (post.OwnerUserId != p.Sub.ActorUserId)
                    await notify.NotifyAsync(LeadNotificationKind.NewLeadAssigned, post.LeadId, null, null, ct);
            }
            else if (p.Settings.NotifyManagersOnUnassigned)
            {
                await notify.NotifyAsync(LeadNotificationKind.UnassignedLead, post.LeadId, null, null, ct);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogWarning("Lead notification failed: {Type}", ex.GetType().Name);
        }
    }

    // ================================================================== reads

    public async Task<Lead?> GetAsync(int id, LeadScope scope, CancellationToken ct = default) =>
        await LeadScopeFilter.Apply(_db.Leads.AsNoTracking(), scope)
            .Include(l => l.Stage)
            .Include(l => l.Source)
            .Include(l => l.LostReason)
            .Include(l => l.Team)
            .Include(l => l.TagMaps).ThenInclude(m => m.Tag)
            .Include(l => l.Property)
            .Include(l => l.Project)
            .Include(l => l.ServiceItem)
            .FirstOrDefaultAsync(l => l.Id == id, ct);

    public async Task<PagedList<LeadListItem>> SearchAsync(LeadSearchQuery query, LeadScope scope, CancellationToken ct = default)
    {
        var settings = await _settings.GetAsync(ct);
        var q = LeadQueryBuilder.Filter(_db, _db.Leads.AsNoTracking(), query, scope, settings, DateTime.UtcNow);

        var page = Math.Max(1, query.Page);
        var size = Math.Clamp(query.PageSize, 1, 200);
        var total = await q.CountAsync(ct);

        q = Sort(q, query.SortBy, query.Desc);

        var rows = await q.Skip((page - 1) * size).Take(size).Select(l => new
        {
            l.Id, l.ReferenceNo, l.Name, l.Phone, l.Email,
            l.StageId, StageEn = l.Stage!.NameEn, StageBn = l.Stage.NameBn, StageType = l.Stage.Type, StageColor = l.Stage.ColorToken,
            l.SourceId, SourceEn = l.Source!.NameEn, SourceBn = l.Source.NameBn,
            l.OwnerUserId,
            OwnerName = _db.Users.Where(u => u.Id == l.OwnerUserId).Select(u => u.FirstName + " " + u.LastName).FirstOrDefault(),
            l.Score, l.Temperature, l.InterestType, l.PropertyId, l.ProjectId, l.ServiceItemId,
            PropertyTitle = l.Property!.Title, ProjectTitle = l.Project!.Title, ServiceName = l.ServiceItem!.NameEn,
            l.CreatedAt, l.LastActivityAt, l.NextFollowUpAt, l.SlaDueAt, l.FirstResponseAt, l.DuplicateCount, l.IsClosed,
            Tags = l.TagMaps.Where(m => !m.Tag!.IsDeleted).Select(m => new { m.Tag!.Id, m.Tag.NameEn, m.Tag.NameBn, m.Tag.ColorToken }).ToList()
        }).ToListAsync(ct);

        var items = rows.Select(r => new LeadListItem(
            r.Id, r.ReferenceNo, r.Name, r.Phone, r.Email,
            r.StageId, r.StageEn, r.StageBn, r.StageType, r.StageColor,
            r.SourceId, r.SourceEn, r.SourceBn,
            r.OwnerUserId, string.IsNullOrWhiteSpace(r.OwnerName) ? null : r.OwnerName!.Trim(),
            r.Score, r.Temperature, r.InterestType, r.PropertyId, r.ProjectId, r.ServiceItemId,
            r.PropertyTitle ?? r.ProjectTitle ?? r.ServiceName,
            r.CreatedAt, r.LastActivityAt, r.NextFollowUpAt, r.SlaDueAt, r.FirstResponseAt, r.DuplicateCount, r.IsClosed,
            r.Tags.Select(t => new LeadTagInfo(t.Id, t.NameEn, t.NameBn, t.ColorToken)).ToList())).ToList();

        return new PagedList<LeadListItem>(items, page, size, total);
    }

    private static IQueryable<Lead> Sort(IQueryable<Lead> q, string? sortBy, bool desc) => (sortBy ?? "activity").ToLowerInvariant() switch
    {
        "created" => desc ? q.OrderByDescending(l => l.CreatedAt).ThenByDescending(l => l.Id) : q.OrderBy(l => l.CreatedAt).ThenBy(l => l.Id),
        "updated" => desc ? q.OrderByDescending(l => l.UpdatedAt ?? l.CreatedAt).ThenByDescending(l => l.Id) : q.OrderBy(l => l.UpdatedAt ?? l.CreatedAt).ThenBy(l => l.Id),
        "followup" => desc ? q.OrderByDescending(l => l.NextFollowUpAt != null).ThenByDescending(l => l.NextFollowUpAt).ThenByDescending(l => l.Id)
                           : q.OrderBy(l => l.NextFollowUpAt == null).ThenBy(l => l.NextFollowUpAt).ThenBy(l => l.Id),
        "score" => desc ? q.OrderByDescending(l => l.Score).ThenByDescending(l => l.Id) : q.OrderBy(l => l.Score).ThenBy(l => l.Id),
        "name" => desc ? q.OrderByDescending(l => l.Name).ThenByDescending(l => l.Id) : q.OrderBy(l => l.Name).ThenBy(l => l.Id),
        "stage" => desc ? q.OrderByDescending(l => l.Stage!.SortOrder).ThenByDescending(l => l.Id) : q.OrderBy(l => l.Stage!.SortOrder).ThenBy(l => l.Id),
        _ => desc ? q.OrderByDescending(l => l.LastActivityAt).ThenByDescending(l => l.Id) : q.OrderBy(l => l.LastActivityAt).ThenBy(l => l.Id)
    };

    public async Task<IReadOnlyList<int>> SearchIdsAsync(LeadSearchQuery query, LeadScope scope, int max, CancellationToken ct = default)
    {
        var settings = await _settings.GetAsync(ct);
        var q = LeadQueryBuilder.Filter(_db, _db.Leads.AsNoTracking(), query, scope, settings, DateTime.UtcNow);
        return await Sort(q, query.SortBy, query.Desc).Select(l => l.Id).Take(Math.Clamp(max, 1, 100000)).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<LeadSourceHistory>> GetSourceHistoryAsync(int leadId, LeadScope scope, CancellationToken ct = default)
    {
        if (!await LeadScopeFilter.Apply(_db.Leads.AsNoTracking(), scope).AnyAsync(l => l.Id == leadId, ct))
            return Array.Empty<LeadSourceHistory>();
        return await _db.LeadSourceHistories.AsNoTracking().Include(h => h.Source)
            .Where(h => h.LeadId == leadId).OrderByDescending(h => h.SubmittedAt).ThenByDescending(h => h.Id).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<LeadConsent>> GetConsentsAsync(int leadId, LeadScope scope, CancellationToken ct = default)
    {
        if (!await LeadScopeFilter.Apply(_db.Leads.AsNoTracking(), scope).AnyAsync(l => l.Id == leadId, ct))
            return Array.Empty<LeadConsent>();
        return await _db.LeadConsents.AsNoTracking().Where(c => c.LeadId == leadId).OrderByDescending(c => c.GivenAt).ToListAsync(ct);
    }

    // ================================================================== update / delete / anonymize

    public async Task<LeadResult> UpdateAsync(int id, LeadUpdate update, LeadScope scope, string actorUserId, CancellationToken ct = default)
    {
        var lead = await LeadScopeFilter.Apply(_db.Leads, scope).FirstOrDefaultAsync(l => l.Id == id, ct);
        if (lead == null) return LeadResult.Fail("leads.err.notFound");
        if (lead.AnonymizedAt != null) return LeadResult.Fail("leads.capture.err.anonymized");

        var phoneKey = LeadNormalizer.NormalizePhone(update.Phone);
        var emailKey = LeadNormalizer.NormalizeEmail(update.Email);
        if (phoneKey == null && emailKey == null) return LeadResult.Fail("leads.err.noContact");
        // The alternate phone is stored in the canonical form the matcher searches ("+" + key), never as typed.
        var altKey = LeadNormalizer.NormalizePhone(update.AlternatePhone);
        var altCanonical = altKey == null ? null : "+" + altKey;

        // An OPEN lead may not take a contact key that another open lead owns (the unique index would refuse it anyway).
        if (!lead.IsClosed && lead.MergedIntoLeadId == null)
        {
            var other = await _duplicates.FindOpenMatchesAsync(phoneKey, emailKey, lead.Id, ct);
            if (other.Count == 0 && altKey != null) other = await _duplicates.FindOpenMatchesAsync(altKey, null, lead.Id, ct);
            if (other.Count > 0) return LeadResult.Fail("leads.err.duplicateContact", other[0].Id);
        }

        if (update.SourceId.HasValue && update.SourceId != lead.SourceId
            && !await _db.LeadSources.AnyAsync(s => s.Id == update.SourceId.Value, ct))
            return LeadResult.Fail("leads.capture.err.noSource");

        if (update.RowVersion != null) _db.Entry(lead).Property(l => l.RowVersion).OriginalValue = update.RowVersion;

        var changed = new List<string>();
        void Set<T>(string field, T oldV, T newV, Action<T> apply) { if (!EqualityComparer<T>.Default.Equals(oldV, newV)) { apply(newV); changed.Add(field); } }

        Set("name", lead.Name, LeadMarkers.Clean(update.Name, 200) ?? lead.Name, v => lead.Name = v);
        Set("phone", lead.Phone, LeadMarkers.Cut(LeadMarkers.Clean(update.Phone, 40), 40), v => lead.Phone = v);
        Set("email", lead.Email, LeadMarkers.Cut(LeadMarkers.Clean(update.Email, 256), 256), v => lead.Email = v);
        Set("alternatePhone", lead.AlternatePhone, altCanonical, v => lead.AlternatePhone = v);
        Set("language", lead.PreferredLanguage, (update.PreferredLanguage ?? lead.PreferredLanguage).StartsWith("bn", StringComparison.OrdinalIgnoreCase) ? "bn" : "en", v => lead.PreferredLanguage = v);
        if (update.SourceId.HasValue) Set("source", lead.SourceId, update.SourceId.Value, v => lead.SourceId = v);
        Set("sourceDetail", lead.SourceDetail, LeadMarkers.Clean(update.SourceDetail, 200), v => lead.SourceDetail = v);
        Set("interest", lead.InterestType, update.InterestType, v => lead.InterestType = v);
        Set("property", lead.PropertyId, await ExistingAsync(_db.Properties.Select(x => x.Id), update.PropertyId, ct), v => lead.PropertyId = v);
        Set("project", lead.ProjectId, await ExistingAsync(_db.Projects.Select(x => x.Id), update.ProjectId, ct), v => lead.ProjectId = v);
        Set("service", lead.ServiceItemId, await ExistingAsync(_db.ServiceItems.Select(x => x.Id), update.ServiceItemId, ct), v => lead.ServiceItemId = v);
        Set("budgetMin", lead.BudgetMin, update.BudgetMin, v => lead.BudgetMin = v);
        Set("budgetMax", lead.BudgetMax, update.BudgetMax, v => lead.BudgetMax = v);
        Set("area", lead.PreferredArea, LeadMarkers.Clean(update.PreferredArea, 200), v => lead.PreferredArea = v);
        Set("timeline", lead.Timeline, update.Timeline, v => lead.Timeline = v);
        Set("expectedValue", lead.ExpectedValue, update.ExpectedValue, v => lead.ExpectedValue = v);

        lead.NormalizedPhone = phoneKey;
        lead.NormalizedEmail = emailKey;
        lead.UpdatedAt = DateTime.UtcNow;

        if (changed.Count > 0)
        {
            // Only field NAMES go to the timeline: no phone / email in the history text.
            await _activities.AddAsync(new LeadActivityRequest
            {
                LeadId = lead.Id, Type = LeadActivityType.FieldsUpdated, Title = "Details updated",
                Body = string.Join(", ", changed), ActorUserId = actorUserId
            }, false, ct);
        }

        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            _db.ChangeTracker.Clear();
            return LeadResult.Fail("leads.err.saveConflict");
        }
        catch (DbUpdateException)
        {
            _db.ChangeTracker.Clear();
            var clash = await _duplicates.FindOpenMatchesAsync(phoneKey, emailKey, lead.Id, ct);
            return clash.Count > 0 ? LeadResult.Fail("leads.err.duplicateContact", clash[0].Id) : LeadResult.Fail("leads.err.saveConflict");
        }

        await _audit.LogAsync("LeadUpdate", "Lead", lead.Id.ToString(), $"Lead {lead.ReferenceNo} updated ({string.Join(", ", changed)})");

        var scoring = _sp.GetService<ILeadScoringService>();
        if (scoring != null && changed.Count > 0)
        {
            try { await scoring.ScoreAsync(lead.Id, LeadScoreTrigger.Updated, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException) { _log.LogWarning("Lead rescoring failed: {Type}", ex.GetType().Name); }
        }
        return LeadResult.Ok(lead.Id);
    }

    private static async Task<int?> ExistingAsync(IQueryable<int> ids, int? id, CancellationToken ct)
    {
        if (id is not > 0) return null;
        var value = id.Value;
        return await ids.AnyAsync(x => x == value, ct) ? value : null;
    }

    public async Task<LeadResult> DeleteAsync(int id, LeadScope scope, string actorUserId, CancellationToken ct = default)
    {
        var lead = await LeadScopeFilter.Apply(_db.Leads, scope).FirstOrDefaultAsync(l => l.Id == id, ct);
        if (lead == null) return LeadResult.Fail("leads.err.notFound");
        // A primary that others were merged into carries their history; deleting it would strand them. Unmerge first.
        if (await _db.Leads.IgnoreQueryFilters().AnyAsync(x => x.MergedIntoLeadId == lead.Id && !x.IsDeleted, ct)) return LeadResult.Fail("leads.err.hasMerged");

        // Soft delete: the row leaves the filtered unique indexes (IsDeleted = 0 in the filter), so the contact can come back as a new lead.
        lead.IsDeleted = true;
        lead.DeletedAt = DateTime.UtcNow;
        lead.DeletedBy = actorUserId;
        await _db.SaveChangesAsync(ct);
        await _audit.LogAsync("LeadDelete", "Lead", lead.Id.ToString(), $"Lead {lead.ReferenceNo} deleted");
        return LeadResult.Ok(lead.Id);
    }

    public async Task<LeadResult> AnonymizeAsync(int id, LeadScope scope, string actorUserId, CancellationToken ct = default)
    {
        var lead = await LeadScopeFilter.Apply(_db.Leads, scope).FirstOrDefaultAsync(l => l.Id == id, ct);
        if (lead == null) return LeadResult.Fail("leads.err.notFound");
        if (lead.AnonymizedAt != null) return LeadResult.Ok(lead.Id);

        var storedFiles = new List<string>();
        try
        {
            var strategy = _db.Database.CreateExecutionStrategy();
            await strategy.ExecuteAsync(async () =>
            {
                storedFiles.Clear();
                await using var tx = _db.Database.IsRelational() ? await _db.Database.BeginTransactionAsync(ct) : null;
                var now = DateTime.UtcNow;

                // The lead plus every lead that was manually merged into it (their personal data lives on too).
                var all = await _db.Leads.IgnoreQueryFilters().Where(x => x.Id == id || x.MergedIntoLeadId == id).ToListAsync(ct);
                var ids = all.Select(x => x.Id).ToList();

                // Keys of the person, captured BEFORE they are blanked: they find the legacy inquiry rows.
                var emailKeys = all.Select(x => x.NormalizedEmail ?? LeadNormalizer.NormalizeEmail(x.Email)).Where(x => x != null).Distinct().ToList();
                var phoneKeys = all.Select(x => x.NormalizedPhone ?? LeadNormalizer.NormalizePhone(x.Phone)).Where(x => x != null).Distinct().ToList();
                var contactIds = all.Where(x => x.LegacyContactId != null).Select(x => x.LegacyContactId!.Value).ToHashSet();
                var consultIds = all.Where(x => x.LegacyConsultId != null).Select(x => x.LegacyConsultId!.Value).ToHashSet();

                foreach (var l in all)
                {
                    l.Name = "[Anonymized]";
                    l.Phone = null; l.Email = null; l.AlternatePhone = null;
                    l.NormalizedPhone = null; l.NormalizedEmail = null;
                    l.Message = null; l.ReferredBy = null; l.SourceDetail = null;
                    l.Referrer = null; l.LandingPage = null; l.IpAddress = null; l.UserAgent = null;
                    l.UtmSource = null; l.UtmMedium = null; l.UtmCampaign = null; l.UtmTerm = null; l.UtmContent = null;
                    l.LostNote = null; l.UserId = null;
                    l.AnonymizedAt = now;
                    l.UpdatedAt = now;
                }

                foreach (var h in await _db.LeadSourceHistories.Where(x => ids.Contains(x.LeadId)).ToListAsync(ct))
                {
                    h.Message = null; h.SubmittedJson = null; h.Referrer = null; h.LandingPage = null;
                    h.UtmSource = null; h.UtmMedium = null; h.UtmCampaign = null;
                }
                foreach (var c in await _db.LeadConsents.Where(x => ids.Contains(x.LeadId)).ToListAsync(ct))
                { c.IpAddress = null; c.UserAgent = null; }
                foreach (var t in await _db.LeadTasks.Where(x => ids.Contains(x.LeadId)).ToListAsync(ct))
                { t.Title = "[removed]"; t.Description = null; t.OutcomeNote = null; }
                foreach (var d in await _db.LeadDocuments.Where(x => ids.Contains(x.LeadId)).ToListAsync(ct))
                {
                    if (!string.IsNullOrEmpty(d.StoragePath)) storedFiles.Add(d.StoragePath);
                    d.IsDeleted = true; d.Title = "[removed]"; d.FileName = "[removed]";
                }

                // AI audit rows may carry prompts / responses (only when "store prompts" was on).
                var aiRuns = await _db.AiRuns.Where(r => r.LeadId != null && ids.Contains(r.LeadId.Value)).ToListAsync(ct);
                foreach (var run in aiRuns) { run.PromptText = null; run.ResponseText = null; }

                // Legacy inquiry rows that the lead was built from, and every legacy row carrying the same email / phone.
                if (emailKeys.Count > 0)
                {
                    var byEmail = await _db.Contacts.IgnoreQueryFilters().Where(c => emailKeys.Contains(c.Email.ToLower())).Select(c => c.Id).ToListAsync(ct);
                    foreach (var cid in byEmail) contactIds.Add(cid);
                    var consultByEmail = await _db.Consults.IgnoreQueryFilters().Where(c => emailKeys.Contains(c.Email.ToLower())).Select(c => c.Id).ToListAsync(ct);
                    foreach (var cid in consultByEmail) consultIds.Add(cid);
                }
                if (phoneKeys.Count > 0)
                {
                    foreach (var row in await _db.Contacts.IgnoreQueryFilters().Where(c => c.Phone != null && c.Phone != "").Select(c => new { c.Id, c.Phone }).ToListAsync(ct))
                        if (phoneKeys.Contains(LeadNormalizer.NormalizePhone(row.Phone))) contactIds.Add(row.Id);
                    foreach (var row in await _db.Consults.IgnoreQueryFilters().Where(c => c.Phone != null && c.Phone != "").Select(c => new { c.Id, c.Phone }).ToListAsync(ct))
                        if (phoneKeys.Contains(LeadNormalizer.NormalizePhone(row.Phone))) consultIds.Add(row.Id);
                }

                var contactIdList = contactIds.ToList();
                foreach (var c in await _db.Contacts.IgnoreQueryFilters().Where(c => contactIdList.Contains(c.Id)).ToListAsync(ct))
                {
                    c.Name = "[Anonymized]";
                    c.Email = $"removed-{c.Id}@anonymized.invalid";
                    c.Phone = null; c.Subject = null; c.Message = "[removed]";
                    c.UpdatedAt = now;
                }
                foreach (var r in await _db.ContactReplies.IgnoreQueryFilters().Where(r => contactIdList.Contains(r.ContactId)).ToListAsync(ct))
                {
                    r.Subject = string.Empty; r.Message = "[removed]"; r.FromName = string.Empty; r.FromEmail = string.Empty;
                    r.ToEmail = string.Empty; r.EmailMessageId = null; r.UpdatedAt = now;
                }
                var consultIdList = consultIds.ToList();
                foreach (var c in await _db.Consults.IgnoreQueryFilters().Where(c => consultIdList.Contains(c.Id)).ToListAsync(ct))
                {
                    c.Name = "[Anonymized]";
                    c.Email = $"removed-{c.Id}@anonymized.invalid";
                    c.Phone = null; c.Content = null; c.IpAddress = null;
                    c.UpdatedAt = now;
                }

                _db.AllowLeadActivityRewrite = true;
                _db.AllowAiRunPromptScrub = true;
                try
                {
                    foreach (var a in await _db.LeadActivities.Where(x => ids.Contains(x.LeadId)).ToListAsync(ct))
                    {
                        a.Body = null;
                        a.DataJson = null;
                        if (a.Type is LeadActivityType.Note or LeadActivityType.Call or LeadActivityType.Email or LeadActivityType.EmailInbound
                            or LeadActivityType.WhatsAppManual or LeadActivityType.Meeting or LeadActivityType.SiteVisit or LeadActivityType.Ai
                            or LeadActivityType.DuplicateMerged or LeadActivityType.Created)
                            a.Title = null;
                        if (a.Type == LeadActivityType.EmailInbound || a.Type == LeadActivityType.Email) a.MessageId = null;
                    }
                    await _db.SaveChangesAsync(ct);
                }
                finally { _db.AllowLeadActivityRewrite = false; _db.AllowAiRunPromptScrub = false; }

                await _activities.AddAsync(new LeadActivityRequest
                {
                    LeadId = id, Type = LeadActivityType.Anonymized, Title = "Personal data removed", ActorUserId = actorUserId
                }, true, ct);

                if (tx != null) await tx.CommitAsync(ct);
            });
        }
        catch (DbUpdateException ex)
        {
            _db.ChangeTracker.Clear();
            _log.LogWarning("Lead anonymize failed: {Type}", ex.GetType().Name);
            return LeadResult.Fail("leads.err.saveConflict");
        }

        // Physical files go only after the database commit succeeded.
        var storage = _sp.GetService<Pipeline.LeadDocumentStorage>();
        if (storage != null) foreach (var f in storedFiles) storage.Delete(f);

        await _audit.LogAsync("LeadAnonymize", "Lead", id.ToString(), $"Lead {lead.ReferenceNo} anonymized");
        return LeadResult.Ok(id);
    }
}
