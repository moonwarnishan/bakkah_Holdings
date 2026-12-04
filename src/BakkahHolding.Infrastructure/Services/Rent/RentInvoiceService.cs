using System.Globalization;
using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Infrastructure.Data;

namespace BakkahHolding.Infrastructure.Services.Rent;

/// <summary>
/// Monthly rent invoices: idempotent generation, grace/late fee, reminders, Pay-now (partial payments allowed),
/// and settlement from the payments module. PaidAmount is always recomputed from Paid payments, so applying the
/// same settlement twice is harmless.
/// </summary>
public sealed class RentInvoiceService : IRentInvoiceService, IRentSupportService
{
    private readonly ApplicationDbContext _db;
    private readonly ISiteSettings _settings;
    private readonly IPaymentService _payments;
    private readonly IPaymentLedgerService _ledger;
    private readonly IEmailService _email;
    private readonly IBookingService _booking;
    private readonly IAuditLogService _audit;
    private readonly ILocalizer _l;
    private readonly ILogger<RentInvoiceService> _logger;
    private readonly RentSettlementService _settlement;

    public RentInvoiceService(
        ApplicationDbContext db, ISiteSettings settings, IPaymentService payments, IPaymentLedgerService ledger,
        IEmailService email, IBookingService booking, IAuditLogService audit, ILocalizer l, ILogger<RentInvoiceService> logger)
    {
        _db = db;
        _settings = settings;
        _payments = payments;
        _ledger = ledger;
        _email = email;
        _booking = booking;
        _audit = audit;
        _l = l;
        _logger = logger;
        _settlement = new RentSettlementService(db, settings);
    }

    // ================================================================== rules

    private int EffectiveGrace(Lease lease) => lease.GraceDaysOverride ?? _settings.Current.Payment.GraceDays;

    public LateFeeResult CalculateLateFee(RentInvoice invoice, Lease lease, DateTime asOfUtc)
    {
        var p = _settings.Current.Payment;
        var grace = Math.Max(0, lease.GraceDaysOverride ?? p.GraceDays);
        var fixedFee = Math.Max(0, lease.LateFeeFixedOverride ?? p.LateFeeFixed);
        var percent = Math.Max(0, lease.LateFeePercentOverride ?? p.LateFeePercent);
        var daysLate = Math.Max(0, (BusinessTime.LocalDate(asOfUtc) - invoice.DueDate.Date).Days);
        if (daysLate <= grace) return new LateFeeResult(0m, daysLate, true);
        var fee = Math.Round(fixedFee + invoice.Amount * percent / 100m, 2, MidpointRounding.AwayFromZero);
        return new LateFeeResult(fee, daysLate, false);
    }

    /// <summary>Derives the status from amounts and dates. Void is terminal.</summary>
    internal static void Reconcile(RentInvoice invoice, int graceDays, DateTime asOfUtc)
    {
        if (invoice.Status == RentInvoiceStatus.Void) return;
        var total = invoice.Amount + invoice.LateFee;
        if (total > 0 && invoice.PaidAmount >= total)
        {
            invoice.Status = RentInvoiceStatus.Paid;
            invoice.PaidAt ??= asOfUtc;
        }
        else if (BusinessTime.LocalDate(asOfUtc) > invoice.DueDate.Date.AddDays(Math.Max(0, graceDays)))
        {
            invoice.Status = RentInvoiceStatus.Overdue;
            invoice.PaidAt = null;
        }
        else
        {
            invoice.Status = invoice.PaidAmount > 0 ? RentInvoiceStatus.PartiallyPaid : RentInvoiceStatus.Unpaid;
            invoice.PaidAt = null;
        }
    }

    // ================================================================== background jobs

    public async Task<int> GenerateDueInvoicesAsync(DateTime asOfUtc, CancellationToken ct = default)
    {
        var today = BusinessTime.LocalDate(asOfUtc);
        var currentStart = new DateTime(today.Year, today.Month, 1);
        var currentEnd = currentStart.AddMonths(1).AddDays(-1);

        var leases = await _db.Leases
            .Where(l => l.Status == LeaseStatus.Active && l.StartDate <= currentEnd && (l.EndDate == null || l.EndDate >= currentStart))
            .ToListAsync(ct);
        if (leases.Count == 0) return 0;

        var ids = leases.Select(l => l.Id).ToList();
        var lastPeriods = await _db.RentInvoices.Where(i => ids.Contains(i.LeaseId))
            .GroupBy(i => i.LeaseId).Select(g => new { LeaseId = g.Key, Last = g.Max(i => i.PeriodStart) })
            .ToDictionaryAsync(x => x.LeaseId, x => x.Last, ct);

        var created = 0;
        foreach (var lease in leases)
        {
            var hasLast = lastPeriods.TryGetValue(lease.Id, out var last);
            // First invoice: current month only (a back-dated lease does not create history). After that: every missed month.
            var month = hasLast ? last.AddMonths(1) : currentStart;
            var firstForLease = !hasLast;
            while (month <= currentStart)
            {
                var periodEnd = month.AddMonths(1).AddDays(-1);
                if (lease.EndDate.HasValue && lease.EndDate.Value.Date < month) break;
                if (lease.StartDate.Date > periodEnd) { month = month.AddMonths(1); continue; }

                var due = new DateTime(month.Year, month.Month, Math.Clamp(lease.DueDay, 1, 28));
                if (firstForLease)
                {
                    if (due < lease.StartDate.Date) due = lease.StartDate.Date;
                    if (due < today) due = today; // new tenants get a fresh due date, not an instant overdue invoice
                }

                var invoice = new RentInvoice
                {
                    InvoiceNo = $"RI-{month:yyyyMM}-{lease.Id:D5}",
                    LeaseId = lease.Id,
                    PeriodStart = month,
                    PeriodEnd = periodEnd,
                    DueDate = due,
                    Amount = lease.MonthlyRent,
                    Currency = lease.Currency,
                    Status = RentInvoiceStatus.Unpaid
                };
                _db.RentInvoices.Add(invoice);
                try
                {
                    await _db.SaveChangesAsync(ct);
                    created++;
                }
                catch (DbUpdateException ex)
                {
                    // Another node/run created the same lease+period first: the unique index keeps this idempotent.
                    _db.Entry(invoice).State = EntityState.Detached;
                    _logger.LogInformation(ex, "Rent invoice {No} already exists, skipped.", invoice.InvoiceNo);
                }
                firstForLease = false;
                month = month.AddMonths(1);
            }
        }
        return created;
    }

    public async Task<int> ApplyLateFeesAsync(DateTime asOfUtc, CancellationToken ct = default)
    {
        var today = BusinessTime.LocalDate(asOfUtc);
        var open = await _db.RentInvoices.Include(i => i.Lease)
            .Where(i => (i.Status == RentInvoiceStatus.Unpaid || i.Status == RentInvoiceStatus.PartiallyPaid || i.Status == RentInvoiceStatus.Overdue)
                        && i.DueDate < today)
            .ToListAsync(ct);

        var changed = 0;
        foreach (var invoice in open)
        {
            if (invoice.Lease == null) continue;
            var beforeStatus = invoice.Status;
            var beforeFee = invoice.LateFee;

            var fee = CalculateLateFee(invoice, invoice.Lease, asOfUtc);
            // The late fee is charged once, when the grace period ends (later rule changes never re-price it).
            if (!fee.InGrace && invoice.LateFee == 0 && fee.Fee > 0) invoice.LateFee = fee.Fee;
            Reconcile(invoice, EffectiveGrace(invoice.Lease), asOfUtc);

            if (invoice.Status == beforeStatus && invoice.LateFee == beforeFee) continue;
            invoice.UpdatedAt = DateTime.UtcNow;
            try
            {
                await _db.SaveChangesAsync(ct);
                changed++;
                if (invoice.LateFee != beforeFee)
                {
                    await _ledger.AppendAsync(new PaymentLedgerEntry
                    {
                        EntryType = LedgerEntryType.Adjustment,
                        Direction = LedgerDirection.None,
                        Amount = invoice.LateFee,
                        Currency = invoice.Currency,
                        UserId = invoice.Lease.TenantUserId,
                        PurposeType = PaymentPurposeType.Rent,
                        PurposeRefId = invoice.Id,
                        Note = $"Late fee added to rent invoice {invoice.InvoiceNo} ({fee.DaysLate} days late)."
                    }, ct);
                }
            }
            catch (DbUpdateConcurrencyException)
            {
                // A payment landed at the same moment; the next run re-evaluates this invoice.
                _db.Entry(invoice).State = EntityState.Detached;
            }
        }
        return changed;
    }

    public async Task<int> SendRemindersAsync(DateTime asOfUtc, CancellationToken ct = default)
    {
        var settings = await _settings.GetAsync(ct);
        var days = settings.Payment.ReminderDays.Where(d => d >= 0 && d <= 90).Distinct().ToList();
        if (days.Count == 0) return 0;

        var today = BusinessTime.LocalDate(asOfUtc);
        var max = today.AddDays(days.Max());
        var candidates = await _db.RentInvoices.Include(i => i.Lease)
            .Where(i => (i.Status == RentInvoiceStatus.Unpaid || i.Status == RentInvoiceStatus.PartiallyPaid)
                        && i.DueDate >= today && i.DueDate <= max)
            .ToListAsync(ct);
        candidates = candidates.Where(i => days.Contains((i.DueDate.Date - today).Days)
                                           && (i.LastReminderAt == null || BusinessTime.LocalDate(i.LastReminderAt.Value) < today)
                                           && i.OutstandingAmount > 0 && i.Lease != null).ToList();
        if (candidates.Count == 0 || !await _email.IsSmtpConfiguredAsync()) return 0;

        var tenantIds = candidates.Select(i => i.Lease!.TenantUserId).Distinct().ToList();
        var tenants = await _db.Users.AsNoTracking().Where(u => tenantIds.Contains(u.Id))
            .Select(u => new { u.Id, u.Email, u.FirstName, u.LastName }).ToDictionaryAsync(u => u.Id, ct);

        // Background threads have no request culture: render in the site's default language.
        var previous = CultureInfo.CurrentUICulture;
        try { CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(settings.Localization.DefaultLanguage == "bn" ? "bn" : "en"); }
        catch (CultureNotFoundException) { }

        var sent = 0;
        try
        {
            var siteName = settings.Branding.SiteName.Get(_l.Language);
            foreach (var invoice in candidates)
            {
                if (!tenants.TryGetValue(invoice.Lease!.TenantUserId, out var tenant) || string.IsNullOrWhiteSpace(tenant.Email)) continue;
                var daysLeft = (invoice.DueDate.Date - today).Days;
                var name = $"{tenant.FirstName} {tenant.LastName}".Trim();
                var amount = FormatMoney(invoice.OutstandingAmount, invoice.Currency, settings);
                var due = invoice.DueDate.ToString("d MMM yyyy", CultureInfo.CurrentUICulture);
                var link = settings.Branding.WebsiteUrl?.TrimEnd('/') + "/User/RentInvoices/Details/" + invoice.Id;
                var subject = _l.Get("rent.email.reminderSubject", invoice.InvoiceNo, daysLeft);
                var body = $"<p>{WebUtility.HtmlEncode(_l.Get("rent.email.greeting", name))}</p>"
                           + $"<p>{WebUtility.HtmlEncode(_l.Get("rent.email.reminderBody", invoice.InvoiceNo, due, amount))}</p>"
                           + (link.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                               ? $"<p><a href=\"{WebUtility.HtmlEncode(link)}\">{WebUtility.HtmlEncode(_l["rent.email.payLink"])}</a></p>"
                               : "")
                           + $"<p>{WebUtility.HtmlEncode(siteName)}</p>";
                bool ok;
                try { ok = await _email.SendEmailAsync(tenant.Email!, subject, body, true); }
                catch (Exception ex) { _logger.LogWarning(ex, "Rent reminder email failed for invoice {No}", invoice.InvoiceNo); ok = false; }
                if (!ok) continue;

                invoice.ReminderCount++;
                invoice.LastReminderAt = DateTime.UtcNow;
                try { await _db.SaveChangesAsync(ct); sent++; }
                catch (DbUpdateConcurrencyException) { _db.Entry(invoice).State = EntityState.Detached; }
            }
        }
        finally { CultureInfo.CurrentUICulture = previous; }
        return sent;
    }

    private static string FormatMoney(decimal amount, string currency, BakkahHolding.Application.Settings.SiteSettingsModel s)
    {
        var symbol = string.IsNullOrWhiteSpace(s.Currency.Symbol) ? currency : s.Currency.Symbol;
        var number = amount.ToString("N2", CultureInfo.InvariantCulture);
        return s.Currency.SymbolBefore ? $"{symbol} {number}" : $"{number} {symbol}";
    }

    // ================================================================== reads

    public Task<RentInvoice?> GetAsync(int id, CancellationToken ct = default) =>
        _db.RentInvoices.Include(i => i.Lease).ThenInclude(l => l!.Property).IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(i => i.Id == id, ct);

    public Task<RentInvoice?> GetForTenantAsync(int id, string tenantUserId, CancellationToken ct = default) =>
        _db.RentInvoices.Include(i => i.Lease).ThenInclude(l => l!.Property).IgnoreQueryFilters().AsNoTracking()
            .FirstOrDefaultAsync(i => i.Id == id && i.Lease!.TenantUserId == tenantUserId && i.Lease.Status != LeaseStatus.Draft, ct);

    public async Task<IReadOnlyList<RentInvoice>> ListForTenantAsync(string tenantUserId, CancellationToken ct = default) =>
        await _db.RentInvoices.Include(i => i.Lease).ThenInclude(l => l!.Property).IgnoreQueryFilters().AsNoTracking()
            .Where(i => i.Lease!.TenantUserId == tenantUserId && i.Lease.Status != LeaseStatus.Draft)
            .OrderByDescending(i => i.PeriodStart).ToListAsync(ct);

    public async Task<IReadOnlyList<RentInvoice>> ListForLeaseAsync(int leaseId, CancellationToken ct = default) =>
        await _db.RentInvoices.AsNoTracking().Where(i => i.LeaseId == leaseId).OrderByDescending(i => i.PeriodStart).ToListAsync(ct);

    public Task<PagedList<RentInvoice>> SearchAsync(RentInvoiceStatus? status, int? leaseId, int page = 1, int pageSize = 20, CancellationToken ct = default) =>
        SearchInvoicesAsync(new RentInvoiceFilter(Status: status, LeaseId: leaseId, Page: page, PageSize: pageSize), ct);

    private IQueryable<RentInvoice> Filtered(RentInvoiceFilter f)
    {
        var q = _db.RentInvoices.Include(i => i.Lease).ThenInclude(l => l!.Property).IgnoreQueryFilters().AsNoTracking().AsQueryable();
        var today = BusinessTime.Today;
        if (f.Status.HasValue) q = q.Where(i => i.Status == f.Status);
        if (f.LeaseId.HasValue) q = q.Where(i => i.LeaseId == f.LeaseId);
        if (f.PropertyId.HasValue) q = q.Where(i => i.Lease!.PropertyId == f.PropertyId);
        if (!string.IsNullOrEmpty(f.TenantUserId)) q = q.Where(i => i.Lease!.TenantUserId == f.TenantUserId);
        if (f.OverdueOnly)
            q = q.Where(i => i.Status != RentInvoiceStatus.Paid && i.Status != RentInvoiceStatus.Void
                             && (i.Status == RentInvoiceStatus.Overdue || i.DueDate < today));
        if (f.DueFrom.HasValue) q = q.Where(i => i.DueDate >= f.DueFrom.Value.Date);
        if (f.DueTo.HasValue) q = q.Where(i => i.DueDate <= f.DueTo.Value.Date);
        if (!string.IsNullOrWhiteSpace(f.Query))
        {
            var term = f.Query.Trim();
            q = q.Where(i => i.InvoiceNo.Contains(term) || (i.Lease!.Property != null && i.Lease.Property.Title.Contains(term)));
        }
        return q;
    }

    public async Task<PagedList<RentInvoice>> SearchInvoicesAsync(RentInvoiceFilter filter, CancellationToken ct = default)
    {
        var page = Math.Max(1, filter.Page);
        var size = Math.Clamp(filter.PageSize, 1, 100);
        var q = Filtered(filter);
        var total = await q.CountAsync(ct);
        var items = await q.OrderBy(i => i.DueDate).ThenBy(i => i.Id).Skip((page - 1) * size).Take(size).ToListAsync(ct);
        return new PagedList<RentInvoice>(items, page, size, total);
    }

    public async Task<RentInvoiceTotals> TotalsAsync(RentInvoiceFilter filter, CancellationToken ct = default)
    {
        var q = Filtered(filter).Where(i => i.Status != RentInvoiceStatus.Void);
        var rows = await q.Select(i => new { i.Amount, i.LateFee, i.PaidAmount }).ToListAsync(ct);
        var billed = rows.Sum(r => r.Amount + r.LateFee);
        var paid = rows.Sum(r => r.PaidAmount);
        return new RentInvoiceTotals(rows.Count, billed, paid, Math.Max(0, billed - paid));
    }

    public async Task<IReadOnlyList<Payment>> PaidPaymentsForInvoiceAsync(int invoiceId, CancellationToken ct = default) =>
        await _db.Payments.AsNoTracking()
            .Where(p => p.PurposeType == PaymentPurposeType.Rent && p.PurposeRefId == invoiceId && p.Status == PaymentStatus.Paid)
            .OrderBy(p => p.PaidAt ?? p.CreatedAt).ToListAsync(ct);

    // ================================================================== Pay now

    public Task<PaymentSessionResult> PayNowAsync(int invoiceId, string tenantUserId, CancellationToken ct = default) =>
        PayInvoiceAsync(invoiceId, tenantUserId, null, ct);

    public async Task<PaymentSessionResult> PayInvoiceAsync(int invoiceId, string tenantUserId, decimal? amount, CancellationToken ct = default)
    {
        var invoice = await _db.RentInvoices.Include(i => i.Lease).FirstOrDefaultAsync(i => i.Id == invoiceId, ct);
        // Ownership: someone else's invoice is indistinguishable from a missing one.
        if (invoice?.Lease == null || invoice.Lease.TenantUserId != tenantUserId || invoice.Lease.Status == LeaseStatus.Draft)
            return PaymentSessionResult.Fail(_l["rent.error.invoiceNotFound"]);
        if (invoice.Status == RentInvoiceStatus.Void) return PaymentSessionResult.Fail(_l["rent.error.invoiceVoid"]);

        // Bring the late fee up to date so the outstanding balance is what the tenant really owes now.
        var now = DateTime.UtcNow;
        if (invoice.Status != RentInvoiceStatus.Paid)
        {
            var fee = CalculateLateFee(invoice, invoice.Lease, now);
            if (!fee.InGrace && invoice.LateFee == 0 && fee.Fee > 0) invoice.LateFee = fee.Fee;
            Reconcile(invoice, EffectiveGrace(invoice.Lease), now);
            try { await _db.SaveChangesAsync(ct); }
            catch (DbUpdateConcurrencyException) { return PaymentSessionResult.Fail(_l["rent.error.tryAgain"]); }
        }

        var outstanding = invoice.OutstandingAmount;
        if (invoice.Status == RentInvoiceStatus.Paid || outstanding <= 0) return PaymentSessionResult.Fail(_l["rent.error.alreadyPaid"]);

        var pay = Math.Round(amount ?? outstanding, 2, MidpointRounding.AwayFromZero);
        if (pay <= 0 || pay > outstanding) return PaymentSessionResult.Fail(_l.Get("rent.error.amountRange", outstanding.ToString("0.00", CultureInfo.InvariantCulture)));

        var s = (await _settings.GetAsync(ct)).Payment;
        if (!s.GatewayConfigured) return PaymentSessionResult.Fail(_l["rent.error.gatewayOff"], exceedsCap: true);
        if (pay > s.MaxGatewayAmount) return PaymentSessionResult.Fail(_l["rent.error.overCap"], exceedsCap: true);
        if (pay < s.MinGatewayAmount) return PaymentSessionResult.Fail(_l["rent.error.belowMin"], exceedsCap: true); // residual dust: offer the bank-transfer path

        var user = await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == tenantUserId, ct);
        if (user == null) return PaymentSessionResult.Fail(_l["rent.error.invoiceNotFound"]);
        var name = $"{user.FirstName} {user.LastName}".Trim();
        if (name.Length == 0) name = user.UserName ?? user.Email ?? "Tenant";

        return await _payments.CreateSessionAsync(new CreatePaymentRequest(
            PaymentPurposeType.Rent, invoice.Id, pay, invoice.Currency, tenantUserId, name, user.Email, user.PhoneNumber,
            $"Rent {invoice.InvoiceNo}", "Rent", user.Address, user.City, user.ZipCode), ct);
    }

    // ================================================================== settlement

    public Task ApplyPaymentAsync(int invoiceId, decimal amount, DateTime paidAt, CancellationToken ct = default) =>
        RecomputePaidAsync(invoiceId, null, paidAt, ct);

    /// <summary>Delegates to <see cref="RentSettlementService"/> (no DI dependency on the payment service, so no cycle).</summary>
    public Task RecomputePaidAsync(int invoiceId, PaymentSettlement? settlement, DateTime paidAt, CancellationToken ct = default) =>
        _settlement.RecomputePaidAsync(invoiceId, settlement, paidAt, ct);

    public async Task VoidAsync(int invoiceId, string adminUserId, CancellationToken ct = default)
    {
        var invoice = await _db.RentInvoices.FirstOrDefaultAsync(i => i.Id == invoiceId, ct);
        if (invoice == null) return;
        // Money already received can never disappear: such an invoice is closed by payment, not voided.
        if (invoice.PaidAmount > 0) throw new InvalidOperationException(_l["rent.error.cannotVoidPaid"]);
        if (invoice.Status == RentInvoiceStatus.Void) return;
        // An open gateway session or submitted bank transfer would settle onto a Void invoice.
        if (await _db.Payments.AsNoTracking().AnyAsync(p => p.PurposeType == PaymentPurposeType.Rent && p.PurposeRefId == invoiceId
                && (p.Status == PaymentStatus.Pending || p.Status == PaymentStatus.Review), ct))
            throw new InvalidOperationException(_l["rent.error.cannotVoidPending"]);
        invoice.Status = RentInvoiceStatus.Void;
        invoice.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        await _audit.LogAsync("Void", nameof(RentInvoice), invoice.Id.ToString(), $"Rent invoice {invoice.InvoiceNo} voided.");
    }

    // ================================================================== support lookups

    public async Task<IReadOnlyDictionary<string, RentParty>> GetPartiesAsync(IEnumerable<string> userIds, CancellationToken ct = default)
    {
        var ids = userIds.Where(i => !string.IsNullOrEmpty(i)).Distinct().ToList();
        if (ids.Count == 0) return new Dictionary<string, RentParty>();
        var rows = await _db.Users.AsNoTracking().Where(u => ids.Contains(u.Id))
            .Select(u => new { u.Id, u.FirstName, u.LastName, u.Email, u.UserName, u.PhoneNumber }).ToListAsync(ct);
        return rows.ToDictionary(u => u.Id, u =>
        {
            var name = $"{u.FirstName} {u.LastName}".Trim();
            return new RentParty(u.Id, name.Length > 0 ? name : (u.UserName ?? u.Email ?? u.Id), u.Email, u.PhoneNumber);
        });
    }

    public async Task<RentParty?> FindPartyByEmailAsync(string email, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(email)) return null;
        var normalized = email.Trim().ToUpperInvariant();
        var user = await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.NormalizedEmail == normalized && u.IsActive, ct);
        if (user == null) return null;
        var name = $"{user.FirstName} {user.LastName}".Trim();
        return new RentParty(user.Id, name.Length > 0 ? name : (user.UserName ?? user.Email ?? user.Id), user.Email, user.PhoneNumber);
    }

    public async Task<IReadOnlyList<RentPropertyOption>> ListRentablePropertiesAsync(int? includePropertyId, CancellationToken ct = default)
    {
        var activeLeaseProps = _db.Leases.Where(l => l.Status == LeaseStatus.Active).Select(l => l.PropertyId);
        return await _db.Properties.AsNoTracking()
            .Where(p => p.IsActive && (p.Id == includePropertyId
                                       || ((p.Status == PropertyStatus.Available || p.Status == PropertyStatus.Rented) && !activeLeaseProps.Contains(p.Id))))
            .OrderBy(p => p.Title)
            .Select(p => new RentPropertyOption(p.Id, p.Title, p.TitleBn, p.RentAmount, p.Status))
            .Take(500).ToListAsync(ct);
    }

    public async Task<IReadOnlyDictionary<int, Property>> GetPropertiesAsync(IEnumerable<int> propertyIds, CancellationToken ct = default)
    {
        var ids = propertyIds.Distinct().ToList();
        return await _db.Properties.AsNoTracking().Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);
    }

    public async Task<int> EndExpiredLeasesAsync(DateTime asOfUtc, CancellationToken ct = default)
    {
        var today = BusinessTime.LocalDate(asOfUtc);
        var expired = await _db.Leases.Where(l => l.Status == LeaseStatus.Active && l.EndDate != null && l.EndDate < today).ToListAsync(ct);
        foreach (var lease in expired)
        {
            lease.Status = LeaseStatus.Ended;
            lease.UpdatedAt = DateTime.UtcNow;
        }
        if (expired.Count == 0) return 0;
        await _db.SaveChangesAsync(ct);
        foreach (var pid in expired.Select(l => l.PropertyId).Distinct())
            await _booking.RecomputePropertyStatusAsync(pid, ct);
        await _audit.LogAsync("AutoEnd", nameof(Lease), null, $"{expired.Count} lease(s) ended automatically after their end date.",
            actor: new AuditActor { UserName = "system" });
        return expired.Count;
    }
}
