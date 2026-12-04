using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Web.Security;
using BakkahHolding.Web.ViewModels.Payments;

namespace BakkahHolding.Web.Controllers;

/// <summary>Where the browser lands after the gateway. Owner only (staff with payments.view may also look).</summary>
[HasPermission(Permissions.Customer.Payments, Permissions.Payments.View)]
public class PaymentResultController : Controller
{
    private readonly IPaymentService _payments;
    private readonly IPermissionService _permissions;

    public PaymentResultController(IPaymentService payments, IPermissionService permissions)
    {
        _payments = payments;
        _permissions = permissions;
    }

    [HttpGet("payments/result/{tranId}")]
    public async Task<IActionResult> Index(string tranId, bool refresh = false, CancellationToken ct = default)
    {
        var payment = await _payments.GetByTranIdAsync(tranId, ct);
        if (payment == null) return NotFound();

        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        var isOwner = !string.IsNullOrEmpty(userId) && payment.UserId == userId;
        if (!isOwner && !await _permissions.HasPermissionAsync(User, Permissions.Payments.View, ct))
            return NotFound(); // do not reveal that the transaction exists

        // "Check again": ask the gateway, but never more often than every 10 seconds per payment.
        if (refresh && payment.Status == PaymentStatus.Pending && payment.Method == PaymentMethod.SslCommerz
            && (payment.LastCheckedAt == null || payment.LastCheckedAt < DateTime.UtcNow.AddSeconds(-10)))
        {
            await _payments.QueryAsync(payment.TranId, ct);
            payment = await _payments.GetByTranIdAsync(tranId, ct) ?? payment;
        }

        var model = new PaymentResultViewModel
        {
            TranId = payment.TranId,
            Status = payment.Status,
            Method = payment.Method,
            Purpose = payment.PurposeType,
            Amount = payment.Amount,
            Currency = payment.Currency,
            PaidAt = payment.PaidAt,
            ContinueUrl = isOwner ? ContinueUrl(payment.PurposeType, payment.PurposeRefId) : "/Admin/Payments/Details/" + payment.Id,
            CanRefresh = payment.Status == PaymentStatus.Pending && payment.Method == PaymentMethod.SslCommerz
        };
        return View(model);
    }

    private static string ContinueUrl(PaymentPurposeType purpose, int refId) => purpose switch
    {
        PaymentPurposeType.Deposit or PaymentPurposeType.Full => "/User/Bookings/Details/" + refId,
        PaymentPurposeType.Installment => "/User/Installments",
        PaymentPurposeType.Rent => "/User/RentInvoices/Details/" + refId,
        PaymentPurposeType.Service => "/User/ServiceRequests/Details/" + refId,
        _ => "/User/Payments"
    };
}
