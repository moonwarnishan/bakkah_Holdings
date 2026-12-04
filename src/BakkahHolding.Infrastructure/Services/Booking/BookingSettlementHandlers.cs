using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Enums;

namespace BakkahHolding.Infrastructure.Services.BookingInstallments;

/// <summary>
/// M8 settlement handlers. IPaymentService calls the handler whose Purpose matches after a payment becomes
/// Paid (or Refunded). They recompute state from the Payment rows, so they are idempotent.
/// </summary>
public abstract class BookingSettlementHandlerBase : IPaymentSettlementHandler
{
    protected BookingSettlementHandlerBase(BookingStateService state) => State = state;

    protected BookingStateService State { get; }

    public abstract PaymentPurposeType Purpose { get; }

    public async Task HandleAsync(PaymentSettlement settlement, CancellationToken ct = default)
    {
        if (settlement.Purpose != Purpose) return;
        if (settlement.Status != PaymentStatus.Paid && settlement.Status != PaymentStatus.Refunded) return;
        await ApplyAsync(settlement, ct);
    }

    protected abstract Task ApplyAsync(PaymentSettlement settlement, CancellationToken ct);
}

public sealed class DepositSettlementHandler : BookingSettlementHandlerBase
{
    public DepositSettlementHandler(BookingStateService state) : base(state) { }
    public override PaymentPurposeType Purpose => PaymentPurposeType.Deposit;
    protected override Task ApplyAsync(PaymentSettlement s, CancellationToken ct) => State.SyncBookingAsync(s.PurposeRefId, s, ct);
}

public sealed class FullPaymentSettlementHandler : BookingSettlementHandlerBase
{
    public FullPaymentSettlementHandler(BookingStateService state) : base(state) { }
    public override PaymentPurposeType Purpose => PaymentPurposeType.Full;
    protected override Task ApplyAsync(PaymentSettlement s, CancellationToken ct) => State.SyncBookingAsync(s.PurposeRefId, s, ct);
}

public sealed class InstallmentSettlementHandler : BookingSettlementHandlerBase
{
    public InstallmentSettlementHandler(BookingStateService state) : base(state) { }
    public override PaymentPurposeType Purpose => PaymentPurposeType.Installment;
    protected override Task ApplyAsync(PaymentSettlement s, CancellationToken ct) => State.SyncInstallmentAsync(s.PurposeRefId, s, DateTime.UtcNow, ct);
}
