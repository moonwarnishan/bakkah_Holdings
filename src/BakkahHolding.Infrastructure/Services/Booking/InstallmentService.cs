using BakkahHolding.Application.Interfaces;
using BakkahHolding.Application.Services.BookingInstallments;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace BakkahHolding.Infrastructure.Services.BookingInstallments;

public sealed class InstallmentService : IInstallmentService
{
    private readonly ApplicationDbContext _db;
    private readonly ISiteSettings _settings;
    private readonly IPaymentService _payments;
    private readonly BookingStateService _state;
    private readonly ILocalizer _loc;

    public InstallmentService(ApplicationDbContext db, ISiteSettings settings, IPaymentService payments, BookingStateService state, ILocalizer loc)
    {
        _db = db;
        _settings = settings;
        _payments = payments;
        _state = state;
        _loc = loc;
    }

    public IReadOnlyList<int> AvailableTenures() =>
        _settings.Current.Payment.EmiTenures
            .Where(t => t > 0 && t <= InstallmentCalculator.MaxTenureMonths)
            .Distinct().OrderBy(t => t).ToList();

    public InstallmentPreview Preview(decimal total, decimal downPayment, int tenureMonths, decimal interestPercent, DateTime firstDueDate) =>
        InstallmentCalculator.Preview(total, downPayment, tenureMonths, interestPercent, firstDueDate);

    // --------------------------------------------------------------------------------------------
    // Plan creation
    // --------------------------------------------------------------------------------------------

    public async Task<InstallmentPlan> CreatePlanAsync(CreateInstallmentPlanRequest request, CancellationToken ct = default)
    {
        var booking = await _db.Bookings.FirstOrDefaultAsync(b => b.Id == request.BookingId, ct)
            ?? throw new InvalidOperationException("Booking not found.");
        if (booking.Status is BookingStatus.Cancelled or BookingStatus.Expired or BookingStatus.Completed)
            throw new InvalidOperationException("Booking is closed.");
        if (booking.InstallmentPlanId.HasValue)
        {
            var existingId = booking.InstallmentPlanId.Value;
            var active = await _db.InstallmentPlans.AnyAsync(p => p.Id == existingId && p.Status != InstallmentPlanStatus.Cancelled, ct);
            if (active) throw new InvalidOperationException("Booking already has an installment plan.");
        }

        var now = DateTime.UtcNow;
        var firstDue = (request.FirstDueDate ?? BusinessTime.LocalDate(now).AddMonths(1)).Date;
        var preview = InstallmentCalculator.Preview(booking.TotalPrice,request.DownPayment, request.TenureMonths, request.InterestPercent, firstDue);

        var plan = new InstallmentPlan
        {
            BookingId = booking.Id,
            TotalAmount = preview.TotalAmount,
            DownPayment = preview.DownPayment,
            FinancedAmount = preview.FinancedAmount,
            InterestPercent = preview.InterestPercent,
            TenureMonths = preview.TenureMonths,
            StartDate = now,
            Status = InstallmentPlanStatus.Active,
            Currency = booking.Currency,
            UseGatewayEmiForDownPayment = request.UseGatewayEmiForDownPayment,
            GatewayEmiInstallments = request.UseGatewayEmiForDownPayment ? request.GatewayEmiInstallments : null,
            CreatedAt = now
        };

        if (preview.DownPayment > 0)
            plan.Installments.Add(new Installment { Number = 0, DueDate = now, Amount = preview.DownPayment, Status = InstallmentStatus.Pending, CreatedAt = now });
        foreach (var line in preview.Lines)
            plan.Installments.Add(new Installment { Number = line.Number, DueDate = line.DueDate, Amount = line.Amount, Status = InstallmentStatus.Pending, CreatedAt = now });

        _db.InstallmentPlans.Add(plan);
        await _db.SaveChangesAsync(ct);

        booking.InstallmentPlanId = plan.Id;
        booking.PaymentMode = BookingPaymentMode.Installment;
        // The booking total is what the customer pays in total: the price plus any interest.
        booking.TotalPrice = preview.TotalAmount + preview.InterestAmount;
        booking.DepositAmount = preview.DownPayment;
        booking.UpdatedAt = now;
        await _db.SaveChangesAsync(ct);
        return plan;
    }

    // --------------------------------------------------------------------------------------------
    // Reads (ownership checked for customers)
    // --------------------------------------------------------------------------------------------

    private IQueryable<InstallmentPlan> PlansWithDetails() =>
        _db.InstallmentPlans.AsNoTracking()
            .Include(p => p.Installments)
            .Include(p => p.Booking).ThenInclude(b => b!.Property).IgnoreQueryFilters();

    public Task<InstallmentPlan?> GetPlanForBookingAsync(int bookingId, CancellationToken ct = default) =>
        PlansWithDetails().Where(p => p.BookingId == bookingId).OrderByDescending(p => p.Id).FirstOrDefaultAsync(ct);

    public Task<InstallmentPlan?> GetPlanForUserAsync(int planId, string userId, CancellationToken ct = default) =>
        PlansWithDetails().FirstOrDefaultAsync(p => p.Id == planId && p.Booking!.UserId == userId, ct);

    public Task<Installment?> GetInstallmentForUserAsync(int installmentId, string userId, CancellationToken ct = default) =>
        _db.Installments.AsNoTracking()
            .Include(i => i.Plan).ThenInclude(p => p!.Booking)
            .FirstOrDefaultAsync(i => i.Id == installmentId && i.Plan!.Booking!.UserId == userId, ct);

    public async Task<IReadOnlyList<InstallmentPlan>> ListPlansForUserAsync(string userId, CancellationToken ct = default) =>
        await PlansWithDetails().Where(p => p.Booking!.UserId == userId).OrderByDescending(p => p.CreatedAt).ToListAsync(ct);

    public async Task<PagedList<InstallmentPlan>> SearchPlansAsync(InstallmentPlanStatus? status, int page = 1, int pageSize = 20, CancellationToken ct = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);
        var q = PlansWithDetails();
        if (status.HasValue) q = q.Where(p => p.Status == status.Value);
        var total = await q.CountAsync(ct);
        var items = await q.OrderByDescending(p => p.CreatedAt).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        return new PagedList<InstallmentPlan>(items, page, pageSize, total);
    }

    // --------------------------------------------------------------------------------------------
    // Pay now
    // --------------------------------------------------------------------------------------------

    public async Task<PaymentSessionResult> PayInstallmentAsync(int installmentId, string userId, CancellationToken ct = default)
    {
        var inst = await _db.Installments.AsNoTracking()
            .Include(i => i.Plan)
            .FirstOrDefaultAsync(i => i.Id == installmentId && i.Plan!.Booking!.UserId == userId, ct);
        if (inst?.Plan == null) return PaymentSessionResult.Fail(_loc["booking.error.notFound"]);

        var plan = inst.Plan;
        var booking = await _db.Bookings.AsNoTracking().Include(b => b.Property).IgnoreQueryFilters().FirstOrDefaultAsync(b => b.Id == plan.BookingId, ct);
        if (booking == null) return PaymentSessionResult.Fail(_loc["booking.error.notFound"]);

        var now = DateTime.UtcNow;
        if (plan.Status != InstallmentPlanStatus.Active
            || booking.Status is BookingStatus.Cancelled or BookingStatus.Expired
            || inst.Status is InstallmentStatus.Paid or InstallmentStatus.Cancelled
            || BookingRules.IsHoldExpired(booking, now))
            return PaymentSessionResult.Fail(_loc["booking.error.nothingDue"]);

        // The down payment confirms the reservation, so it comes first.
        if (inst.Number > 0)
        {
            var downUnpaid = await _db.Installments.AsNoTracking().AnyAsync(i =>
                i.InstallmentPlanId == inst.InstallmentPlanId && i.Number == 0
                && i.Status != InstallmentStatus.Paid && i.Status != InstallmentStatus.Cancelled, ct);
            if (downUnpaid) return PaymentSessionResult.Fail(_loc["booking.error.payDownFirst"]);
        }

        var amount = InstallmentCalculator.Round(inst.OutstandingAmount);
        if (amount <= 0) return PaymentSessionResult.Fail(_loc["booking.error.nothingDue"]);

        var pay = (await _settings.GetAsync(ct)).Payment;
        // A residual (for example a small late fee) under the gateway minimum cannot start a session: point the customer to bank transfer.
        if (pay.GatewayConfigured && amount < pay.MinGatewayAmount)
            return PaymentSessionResult.Fail(_loc["booking.error.belowGatewayMin"], exceedsCap: true);
        var useEmi = inst.Number == 0 && plan.UseGatewayEmiForDownPayment && pay.GatewayEmiEnabled;

        var title = booking.Property?.Title ?? booking.ReferenceNo;
        var product = inst.Number == 0
            ? $"{title} - {booking.ReferenceNo} / {_loc["booking.downPayment"]}"
            : $"{title} - {booking.ReferenceNo} / #{inst.Number}";
        if (product.Length > 100) product = product[..100];

        var request = new CreatePaymentRequest(
            PaymentPurposeType.Installment, inst.Id, amount, plan.Currency, userId,
            string.IsNullOrWhiteSpace(booking.ContactName) ? _loc["booking.customer"] : booking.ContactName!,
            booking.ContactEmail, booking.ContactPhone, product, "Real Estate",
            booking.Property?.Address, booking.Property?.City, booking.Property?.ZipCode,
            useEmi, useEmi ? plan.GatewayEmiInstallments : null);

        return await _payments.CreateSessionAsync(request, ct);
    }

    /// <summary>
    /// Recomputes the installment (and plan, booking, property) from settled payments. The amount and time are
    /// informational; the paid total always comes from the Payment rows so repeated calls never double count.
    /// </summary>
    public Task ApplyPaymentAsync(int installmentId, decimal amount, DateTime paidAt, CancellationToken ct = default) =>
        _state.SyncInstallmentAsync(installmentId, null, paidAt, ct);

    // --------------------------------------------------------------------------------------------
    // Overdue + cancel
    // --------------------------------------------------------------------------------------------

    public async Task<int> MarkOverdueAsync(DateTime asOfUtc, CancellationToken ct = default)
    {
        var pay = (await _settings.GetAsync(ct)).Payment;
        var grace = Math.Max(0, pay.GraceDays);
        var cutoff = BusinessTime.LocalDate(asOfUtc).AddDays(-grace);

        var candidates = await _db.Installments
            .Include(i => i.Plan)
            .Where(i => i.Number > 0
                && (i.Status == InstallmentStatus.Pending || i.Status == InstallmentStatus.PartiallyPaid)
                && i.DueDate < cutoff
                && i.Plan!.Status == InstallmentPlanStatus.Active)
            .OrderBy(i => i.DueDate)
            .Take(500)
            .ToListAsync(ct);

        foreach (var inst in candidates)
        {
            inst.Status = InstallmentStatus.Overdue;
            inst.UpdatedAt = asOfUtc;
            if (inst.LateFee <= 0)
            {
                var fee = InstallmentCalculator.Round(Math.Max(0, pay.LateFeeFixed) + InstallmentCalculator.PercentOf(inst.Amount, pay.LateFeePercent));
                if (fee > 0) inst.LateFee = fee;
            }
        }

        if (candidates.Count == 0) return 0;
        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            foreach (var entry in ex.Entries) await entry.ReloadAsync(ct);
            return 0;
        }
        return candidates.Count;
    }

    public async Task CancelPlanAsync(int planId, string adminUserId, CancellationToken ct = default)
    {
        var plan = await _db.InstallmentPlans.Include(p => p.Installments).FirstOrDefaultAsync(p => p.Id == planId, ct)
            ?? throw new InvalidOperationException("Plan not found.");
        if (plan.Status == InstallmentPlanStatus.Cancelled) return;

        var now = DateTime.UtcNow;
        plan.Status = InstallmentPlanStatus.Cancelled;
        plan.UpdatedAt = now;
        foreach (var line in plan.Installments.Where(i => i.Status != InstallmentStatus.Paid && i.Status != InstallmentStatus.Cancelled))
        {
            line.Status = InstallmentStatus.Cancelled;
            line.UpdatedAt = now;
        }
        await _db.SaveChangesAsync(ct);
    }
}
