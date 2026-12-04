using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Application.Settings;
using BakkahHolding.Infrastructure.Services.BookingInstallments;

namespace BakkahHolding.Web.Controllers;

/// <summary>Shared helpers for the M8 booking / installment controllers (public, user and admin areas).</summary>
public abstract class BookingControllerBase : Controller
{
    protected string? CurrentUserId => User.FindFirstValue(ClaimTypes.NameIdentifier);

    protected string AdminId => User.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;

    /// <summary>The manual bank-transfer page owned by the payments module.</summary>
    protected static string BankTransferUrl(BookingDue due) => BookingRules.BankTransferUrl(due.Purpose, due.RefId, due.Amount);

    /// <summary>
    /// Turns a payment-session result into a redirect: to the gateway on success, or to the bank-transfer page when
    /// the amount is over the gateway cap / the gateway is off. Returns null when the caller must show the error.
    /// </summary>
    protected IActionResult? RedirectAfterPayment(PaymentSessionResult result, BookingDue? due, SiteSettingsModel site)
    {
        if (result.Success && IsSafeGatewayUrl(result.RedirectUrl))
            return Redirect(result.RedirectUrl!);

        if (!result.Success && due != null && site.Payment.Bank.Enabled
            && (result.ExceedsGatewayCap || !site.Payment.GatewayConfigured))
        {
            TempData["Error"] = result.Error;
            return Redirect(BankTransferUrl(due));
        }

        return null;
    }

    private static bool IsSafeGatewayUrl(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps;
}
