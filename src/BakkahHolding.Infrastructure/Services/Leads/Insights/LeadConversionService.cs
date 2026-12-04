using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Application.Services.Leads;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Infrastructure.Data;
using Microsoft.Extensions.Logging;

namespace BakkahHolding.Infrastructure.Services.Leads.Insights;

/// <summary>
/// LM5 conversion: lead -> Booking / Lease / ServiceRequest through the existing services, carrying contact + interest, then the lead is
/// moved to the first Won stage and linked both ways (Lead.Converted*Id, Lead.UserId). The target is created FIRST: when it fails the lead is
/// untouched. When the lead update or the Won move fails afterwards, the created target is cancelled again (compensation) and the lead is restored.
/// Account resolution never trusts unverified data: only a CONFIRMED account with the lead's email is reused.
/// </summary>
public sealed class LeadConversionService : ILeadConversionService, ILeadConversionLookup
{
    private readonly ApplicationDbContext _db;
    private readonly UserManager<ApplicationUser> _users;
    private readonly IBookingService _bookings;
    private readonly ILeaseService _leases;
    private readonly IServiceRequestService _serviceRequests;
    private readonly ILeadPipelineService _pipeline;
    private readonly ILeadActivityService _activities;
    private readonly IAuditLogService _audit;
    private readonly ILogger<LeadConversionService> _log;

    public LeadConversionService(ApplicationDbContext db, UserManager<ApplicationUser> users, IBookingService bookings,
        ILeaseService leases, IServiceRequestService serviceRequests, ILeadPipelineService pipeline,
        ILeadActivityService activities, IAuditLogService audit, ILogger<LeadConversionService> log)
    {
        _db = db;
        _users = users;
        _bookings = bookings;
        _leases = leases;
        _serviceRequests = serviceRequests;
        _pipeline = pipeline;
        _activities = activities;
        _audit = audit;
        _log = log;
    }

    // ------------------------------------------------------------------ booking

    public async Task<LeadConversionResult> ConvertToBookingAsync(LeadConvertToBooking request, bool createAccountIfMissing,
        LeadScope scope, string actorUserId, CancellationToken ct = default)
    {
        var prep = await PrepareAsync(request.LeadId, createAccountIfMissing, scope, ct);
        if (prep.Error != null) return prep.Error;
        var lead = prep.Lead!;

        var created = await _bookings.CreateAsync(new CreateBookingRequest(
            request.PropertyId, prep.UserId!, request.PaymentMode, ContactName(lead), ContactPhone(lead, prep.User!), ContactEmail(lead, prep.User!),
            Notes(lead, request.Notes, 1000), request.TenureMonths, request.DownPayment), ct);
        if (!created.Success || created.Booking == null)
        {
            await DiscardCreatedAccountAsync(prep);
            return LeadConversionResult.Fail("leads.insights.err.serviceFailed", created.Error);
        }

        var booking = created.Booking;
        return await FinishAsync(lead, prep, scope, actorUserId, "booking", booking.Id, booking.ReferenceNo,
            apply: l =>
            {
                l.ConvertedBookingId = booking.Id;
                if (l.PropertyId == null) l.PropertyId = request.PropertyId;
                if (l.InterestType == LeadInterestType.Unknown) l.InterestType = LeadInterestType.BuyProperty;
                if (l.ExpectedValue == null && booking.TotalPrice > 0) l.ExpectedValue = booking.TotalPrice;
            },
            undoTarget: () => _bookings.CancelAsync(booking.Id, actorUserId, true, "Lead conversion rolled back", ct), ct);
    }

    // ------------------------------------------------------------------ lease

    public async Task<LeadConversionResult> ConvertToLeaseAsync(LeadConvertToLease request, bool createAccountIfMissing,
        LeadScope scope, string actorUserId, CancellationToken ct = default)
    {
        if (request.MonthlyRent <= 0 || request.SecurityDeposit < 0 || request.DueDay is < 1 or > 28
            || (request.EndDate.HasValue && request.EndDate.Value.Date < request.StartDate.Date))
            return LeadConversionResult.Fail("leads.insights.err.leaseInvalid");

        var prep = await PrepareAsync(request.LeadId, createAccountIfMissing, scope, ct);
        if (prep.Error != null) return prep.Error;
        var lead = prep.Lead!;

        var created = await _leases.CreateAsync(new CreateLeaseRequest(
            request.PropertyId, prep.UserId!, request.StartDate, request.EndDate, request.MonthlyRent, request.SecurityDeposit,
            request.DueDay, null, null, null, Notes(lead, request.Notes, 1000)), ct);
        if (!created.Success || created.Lease == null)
        {
            await DiscardCreatedAccountAsync(prep);
            return LeadConversionResult.Fail("leads.insights.err.serviceFailed", created.Error);
        }

        var lease = created.Lease;
        return await FinishAsync(lead, prep, scope, actorUserId, "lease", lease.Id, "LS-" + lease.Id.ToString(CultureInfo.InvariantCulture),
            apply: l =>
            {
                l.ConvertedLeaseId = lease.Id;
                if (l.PropertyId == null) l.PropertyId = request.PropertyId;
                if (l.InterestType == LeadInterestType.Unknown) l.InterestType = LeadInterestType.RentProperty;
                // Forecast / Won value of a lease = one year of rent (documented in the reports).
                if (l.ExpectedValue == null) l.ExpectedValue = request.MonthlyRent * 12m;
            },
            undoTarget: () => _leases.EndAsync(lease.Id, actorUserId, true, ct), ct);
    }

    // ------------------------------------------------------------------ service request

    public async Task<LeadConversionResult> ConvertToServiceRequestAsync(LeadConvertToServiceRequest request, bool createAccountIfMissing,
        LeadScope scope, string actorUserId, CancellationToken ct = default)
    {
        var prep = await PrepareAsync(request.LeadId, createAccountIfMissing, scope, ct);
        if (prep.Error != null) return prep.Error;
        var lead = prep.Lead!;

        var created = await _serviceRequests.SubmitAsync(new SubmitServiceRequest(
            request.ServiceItemId, prep.UserId!, ContactName(lead), ContactPhone(lead, prep.User!), ContactEmail(lead, prep.User!),
            request.Address, lead.PropertyId, request.PreferredDate, Notes(lead, request.Notes, 2000)), ct);
        if (!created.Success || created.Request == null)
        {
            await DiscardCreatedAccountAsync(prep);
            return LeadConversionResult.Fail("leads.insights.err.serviceFailed", created.Error);
        }

        var sr = created.Request;
        return await FinishAsync(lead, prep, scope, actorUserId, "service", sr.Id, sr.ReferenceNo,
            apply: l =>
            {
                l.ConvertedServiceRequestId = sr.Id;
                if (l.ServiceItemId == null) l.ServiceItemId = request.ServiceItemId;
                if (l.InterestType == LeadInterestType.Unknown) l.InterestType = LeadInterestType.Service;
            },
            undoTarget: () => _serviceRequests.CancelAsync(sr.Id, actorUserId, true, "Lead conversion rolled back", ct), ct);
    }

    // ------------------------------------------------------------------ shared conversion steps

    private sealed record Prepared(Lead? Lead, string? UserId, ApplicationUser? User, int WonStageId, bool AccountCreated, LeadConversionResult? Error);

    /// <summary>Scope + state checks, Won stage, customer account. Nothing is written to the lead here.</summary>
    private async Task<Prepared> PrepareAsync(int leadId, bool createAccountIfMissing, LeadScope scope, CancellationToken ct)
    {
        Prepared Fail(string key) => new(null, null, null, 0, false, LeadConversionResult.Fail(key));

        var lead = await LeadScopeFilter.Apply(_db.Leads, scope).FirstOrDefaultAsync(l => l.Id == leadId, ct);
        if (lead == null || lead.MergedIntoLeadId != null) return Fail("leads.err.notFound");
        if (lead.AnonymizedAt != null) return Fail("leads.insights.err.anonymized");
        if (lead.ConvertedBookingId != null || lead.ConvertedLeaseId != null || lead.ConvertedServiceRequestId != null)
            return Fail("leads.err.alreadyConverted");
        if (lead.IsClosed) return Fail("leads.err.closed");

        var wonStageId = await _db.LeadStages.AsNoTracking().Where(s => s.IsActive && s.Type == LeadStageType.Won)
            .OrderBy(s => s.SortOrder).ThenBy(s => s.Id).Select(s => s.Id).FirstOrDefaultAsync(ct);
        if (wonStageId == 0) return Fail("leads.insights.err.noWonStage");

        var resolved = await ResolveAccountAsync(lead, createAccountIfMissing, ct);
        if (resolved.ErrorKey != null) return Fail(resolved.ErrorKey);
        return new Prepared(lead, resolved.User!.Id, resolved.User, wonStageId, resolved.Created, null);
    }

    /// <summary>
    /// The customer account is created while the conversion is prepared. When the target (booking, lease, service request) refuses,
    /// that account must not stay behind: nothing is created by a failed conversion.
    /// </summary>
    private async Task DiscardCreatedAccountAsync(Prepared prep)
    {
        if (!prep.AccountCreated || prep.User == null) return;
        try
        {
            var deleted = await _users.DeleteAsync(prep.User);
            if (!deleted.Succeeded) _log.LogWarning("Lead conversion: the account created for a failed conversion could not be removed");
        }
        catch (Exception ex)
        {
            _log.LogWarning("Lead conversion: removing the account of a failed conversion failed: {Type}", ex.GetType().Name);
        }
    }

    private async Task<LeadConversionResult> FinishAsync(Lead lead, Prepared prep, LeadScope scope, string actorUserId, string kind,
        int targetId, string reference, Action<Lead> apply, Func<Task> undoTarget, CancellationToken ct)
    {
        var snapshot = new { lead.ConvertedBookingId, lead.ConvertedLeaseId, lead.ConvertedServiceRequestId, lead.ConvertedAt,
            lead.UserId, lead.PropertyId, lead.ServiceItemId, lead.InterestType, lead.ExpectedValue };
        try
        {
            apply(lead);
            lead.ConvertedAt = DateTime.UtcNow;
            lead.UserId ??= prep.UserId;
            lead.UpdatedAt = DateTime.UtcNow;
            await _activities.AddAsync(new LeadActivityRequest
            {
                LeadId = lead.Id,
                Type = LeadActivityType.Converted,
                ActorUserId = actorUserId,
                Title = $"Converted to {kind} {reference}",
                DataJson = JsonSerializer.Serialize(new { kind, targetId, reference, accountCreated = prep.AccountCreated })
            }, saveChanges: false, ct);
            await _db.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (ex is DbUpdateException or DbUpdateConcurrencyException)
        {
            _log.LogError("Lead {LeadId}: saving the conversion link failed, undoing the {Kind}: {Type}", lead.Id, kind, ex.GetType().Name);
            await SafeUndoAsync(undoTarget, kind, lead.Id);
            DetachLeadChanges();
            await RestoreUserAndDiscardAsync(lead.Id, snapshot.UserId, prep, ct);
            return LeadConversionResult.Fail("leads.err.saveConflict");
        }

        var moved = await _pipeline.MoveToStageAsync(lead.Id, prep.WonStageId, null, null, scope, actorUserId, ct);
        if (!moved.Success)
        {
            _log.LogWarning("Lead {LeadId}: moving to Won failed after {Kind} was created ({Error}); undoing", lead.Id, kind, moved.ErrorKey);
            await SafeUndoAsync(undoTarget, kind, lead.Id);
            try
            {
                var fresh = await _db.Leads.FirstOrDefaultAsync(l => l.Id == lead.Id, ct);
                if (fresh != null)
                {
                    fresh.ConvertedBookingId = snapshot.ConvertedBookingId;
                    fresh.ConvertedLeaseId = snapshot.ConvertedLeaseId;
                    fresh.ConvertedServiceRequestId = snapshot.ConvertedServiceRequestId;
                    fresh.ConvertedAt = snapshot.ConvertedAt;
                    fresh.PropertyId = snapshot.PropertyId;
                    fresh.ServiceItemId = snapshot.ServiceItemId;
                    fresh.InterestType = snapshot.InterestType;
                    fresh.ExpectedValue = snapshot.ExpectedValue;
                    fresh.UserId = snapshot.UserId;
                    await _db.SaveChangesAsync(ct);
                }
            }
            catch (Exception ex)
            {
                _log.LogError("Lead {LeadId}: could not restore the lead after a failed Won move: {Type}", lead.Id, ex.GetType().Name);
            }
            await DiscardCreatedAccountAsync(prep);
            return LeadConversionResult.Fail(moved.ErrorKey ?? "leads.insights.err.moveFailed");
        }

        await _audit.LogAsync("lead.converted", nameof(Lead), lead.Id.ToString(CultureInfo.InvariantCulture),
            $"Lead {lead.ReferenceNo} converted to {kind} {reference}", new { kind, targetId });
        return new LeadConversionResult(true, null, lead.Id, targetId, reference);
    }

    private async Task SafeUndoAsync(Func<Task> undo, string kind, int leadId)
    {
        try { await undo(); }
        catch (Exception ex) { _log.LogError("Lead {LeadId}: could not cancel the {Kind} created for the conversion: {Type}", leadId, kind, ex.GetType().Name); }
    }

    /// <summary>The lead must stop referencing the just-created account (Restrict FK) before that account can be removed.</summary>
    private async Task RestoreUserAndDiscardAsync(int leadId, string? originalUserId, Prepared prep, CancellationToken ct)
    {
        try
        {
            var fresh = await _db.Leads.FirstOrDefaultAsync(l => l.Id == leadId, ct);
            if (fresh != null && fresh.UserId != originalUserId)
            {
                fresh.UserId = originalUserId;
                await _db.SaveChangesAsync(ct);
            }
        }
        catch (Exception ex)
        {
            _log.LogError("Lead {LeadId}: could not unlink the account after a failed conversion save: {Type}", leadId, ex.GetType().Name);
            return;
        }
        await DiscardCreatedAccountAsync(prep);
    }

    private void DetachLeadChanges()
    {
        foreach (var entry in _db.ChangeTracker.Entries().Where(e => e.State != EntityState.Unchanged && e.Entity is Lead or LeadActivity).ToList())
            entry.State = EntityState.Detached;
    }

    // ------------------------------------------------------------------ account

    private sealed record Resolved(ApplicationUser? User, string? ErrorKey, bool Created);

    private async Task<Resolved> ResolveAccountAsync(Lead lead, bool createIfMissing, CancellationToken ct)
    {
        if (!string.IsNullOrEmpty(lead.UserId))
        {
            var linked = await _users.FindByIdAsync(lead.UserId);
            return linked is { IsActive: true } ? new Resolved(linked, null, false) : new Resolved(null, "leads.insights.err.accountInactive", false);
        }

        var emailKey = lead.NormalizedEmail ?? LeadNormalizer.NormalizeEmail(lead.Email);
        if (emailKey == null) return new Resolved(null, "leads.insights.err.needEmailForAccount", false);

        var existing = await _users.FindByEmailAsync(emailKey);
        if (existing != null)
        {
            if (!existing.IsActive) return new Resolved(null, "leads.insights.err.accountInactive", false);
            // Never attach staff-created records to an account whose email nobody has proven to own.
            return !await EmailProof.IsUnverifiedAsync(_users, existing) ? new Resolved(existing, null, false) : new Resolved(null, "leads.insights.err.accountUnconfirmed", false);
        }

        if (!createIfMissing) return new Resolved(null, "leads.err.noAccount", false);

        var (first, last) = SplitName(lead.Name);
        var user = new ApplicationUser
        {
            UserName = emailKey,
            Email = emailKey,
            FirstName = first,
            LastName = last,
            PhoneNumber = Cut(lead.Phone, 40),
            // Confirmed so the customer can set a password through "forgot password"; the account has no password until then.
            EmailConfirmed = true,
            IsActive = true
        };
        var created = await _users.CreateAsync(user);
        if (!created.Succeeded) return new Resolved(null, "leads.insights.err.accountCreateFailed", false);
        await _users.AddToRoleAsync(user, RoleNames.User);
        await _audit.LogAsync("lead.account.created", nameof(Lead), lead.Id.ToString(CultureInfo.InvariantCulture),
            $"Customer account created from lead {lead.ReferenceNo}", null);
        return new Resolved(user, null, true);
    }

    public async Task<LeadAccountPreview> PreviewAccountAsync(int leadId, LeadScope scope, CancellationToken ct = default)
    {
        var lead = await LeadScopeFilter.Apply(_db.Leads.AsNoTracking(), scope).FirstOrDefaultAsync(l => l.Id == leadId, ct);
        if (lead == null) return new LeadAccountPreview(LeadAccountState.NoEmail, null, null);

        if (!string.IsNullOrEmpty(lead.UserId))
        {
            var linked = await _db.Users.AsNoTracking().Where(u => u.Id == lead.UserId)
                .Select(u => new { u.FirstName, u.LastName, u.Email }).FirstOrDefaultAsync(ct);
            return new LeadAccountPreview(LeadAccountState.Linked, linked == null ? null : (linked.FirstName + " " + linked.LastName).Trim(), linked?.Email);
        }

        var emailKey = lead.NormalizedEmail ?? LeadNormalizer.NormalizeEmail(lead.Email);
        if (emailKey == null) return new LeadAccountPreview(LeadAccountState.NoEmail, null, null);

        var existingUser = await _users.FindByEmailAsync(emailKey);
        if (existingUser == null) return new LeadAccountPreview(LeadAccountState.CanCreate, null, emailKey);
        var name = (existingUser.FirstName + " " + existingUser.LastName).Trim();
        return new LeadAccountPreview(!await EmailProof.IsUnverifiedAsync(_users, existingUser) ? LeadAccountState.Matched : LeadAccountState.Unconfirmed, name, existingUser.Email);
    }

    // ------------------------------------------------------------------ link on registration

    public async Task<int> LinkUserAccountAsync(string userId, string? email, string? phone, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(userId)) return 0;
        var user = await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (user == null || !user.IsActive) return 0;
        // Self-registration that was auto-confirmed without a mailbox round trip proves nothing about the address.
        var emailProven = user.EmailConfirmed && !await _db.UserClaims.AnyAsync(c => c.UserId == userId && c.ClaimType == EmailProof.UnverifiedClaimType, ct);

        // Only values the account itself owns AND has verified count; the arguments can only narrow, never widen.
        var ownEmail = emailProven ? LeadNormalizer.NormalizeEmail(user.Email) : null;
        var emailKey = ownEmail != null && (string.IsNullOrWhiteSpace(email) || LeadNormalizer.NormalizeEmail(email) == ownEmail) ? ownEmail : null;
        var ownPhone = user.PhoneNumberConfirmed ? LeadNormalizer.NormalizePhone(user.PhoneNumber) : null;
        var phoneKey = ownPhone != null && (string.IsNullOrWhiteSpace(phone) || LeadNormalizer.NormalizePhone(phone) == ownPhone) ? ownPhone : null;
        if (emailKey == null && phoneKey == null) return 0;

        // Same definition of "same person" as the duplicate matcher: primary keys, the alternate phone and the keys of merged secondaries.
        var altPhone = phoneKey == null ? null : "+" + phoneKey;
        var viaMerged = _db.Leads.Where(s => s.MergedIntoLeadId != null
                && ((emailKey != null && s.NormalizedEmail == emailKey) || (phoneKey != null && (s.NormalizedPhone == phoneKey || s.AlternatePhone == altPhone))))
            .Select(s => s.MergedIntoLeadId);
        var leads = await _db.Leads.Where(l => l.UserId == null && l.AnonymizedAt == null && l.MergedIntoLeadId == null
            && ((emailKey != null && l.NormalizedEmail == emailKey) || (phoneKey != null && (l.NormalizedPhone == phoneKey || l.AlternatePhone == altPhone))
                || viaMerged.Contains(l.Id)))
            .Take(50).ToListAsync(ct);
        if (leads.Count == 0) return 0;

        foreach (var lead in leads)
        {
            lead.UserId = userId;
            lead.UpdatedAt = DateTime.UtcNow;
            await _activities.AddAsync(new LeadActivityRequest
            {
                LeadId = lead.Id,
                Type = LeadActivityType.UserLinked,
                IsSystem = true,
                Title = "Linked to customer account",
                DataJson = JsonSerializer.Serialize(new { userId })
            }, saveChanges: false, ct);
        }
        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex)
        {
            _log.LogWarning("Linking leads to user {UserId} failed: {Type}", userId, ex.GetType().Name);
            DetachLeadChanges();
            return 0;
        }
        return leads.Count;
    }

    // ------------------------------------------------------------------ pickers

    public async Task<IReadOnlyList<LeadConvertOption>> GetBookablePropertiesAsync(int? includePropertyId, CancellationToken ct = default) =>
        await _db.Properties.AsNoTracking()
            .Where(p => p.IsActive && (p.Id == includePropertyId || (p.Status == PropertyStatus.Available && p.Price > 0)))
            .OrderBy(p => p.Title).Take(500)
            .Select(p => new LeadConvertOption(p.Id, p.Title, p.TitleBn, p.Price, p.CurrencyCode)).ToListAsync(ct);

    public async Task<IReadOnlyList<LeadConvertOption>> GetRentablePropertiesAsync(int? includePropertyId, CancellationToken ct = default)
    {
        var activeLeaseProps = _db.Leases.Where(l => l.Status == LeaseStatus.Active).Select(l => l.PropertyId);
        return await _db.Properties.AsNoTracking()
            .Where(p => p.IsActive && (p.Id == includePropertyId
                || ((p.Status == PropertyStatus.Available || p.Status == PropertyStatus.Rented) && !activeLeaseProps.Contains(p.Id))))
            .OrderBy(p => p.Title).Take(500)
            .Select(p => new LeadConvertOption(p.Id, p.Title, p.TitleBn, p.RentAmount, p.CurrencyCode)).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<LeadConvertOption>> GetServiceItemsAsync(int? includeItemId, CancellationToken ct = default) =>
        await _db.ServiceItems.AsNoTracking()
            .Where(i => i.Id == includeItemId || (i.IsActive && i.Category!.IsActive))
            .OrderBy(i => i.NameEn).Take(500)
            .Select(i => new LeadConvertOption(i.Id, i.NameEn, i.NameBn, i.BasePrice, i.Currency)).ToListAsync(ct);

    // ------------------------------------------------------------------ helpers

    private static string ContactName(Lead lead) => string.IsNullOrWhiteSpace(lead.Name) ? "Customer" : lead.Name.Trim();

    private static string ContactPhone(Lead lead, ApplicationUser user) =>
        (!string.IsNullOrWhiteSpace(lead.Phone) ? lead.Phone : user.PhoneNumber ?? string.Empty).Trim();

    private static string? ContactEmail(Lead lead, ApplicationUser user) =>
        !string.IsNullOrWhiteSpace(lead.Email) ? lead.Email.Trim() : user.Email;

    /// <summary>Operator notes + the lead reference (no personal data). Length capped to the target column.</summary>
    private static string Notes(Lead lead, string? notes, int max)
    {
        var text = string.IsNullOrWhiteSpace(notes) ? $"Lead {lead.ReferenceNo}" : $"{notes.Trim()} (Lead {lead.ReferenceNo})";
        return text.Length <= max ? text : text[..max];
    }

    private static (string First, string Last) SplitName(string? name)
    {
        var parts = (name ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0) return ("Customer", string.Empty);
        return (Cut(parts[0], 50)!, parts.Length > 1 ? Cut(string.Join(' ', parts.Skip(1)), 50)! : string.Empty);
    }

    private static string? Cut(string? s, int max) => s == null ? null : (s.Length <= max ? s : s[..max]);
}
