using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Application.Settings;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Web.Security;
using BakkahHolding.Web.ViewModels.Payments;

namespace BakkahHolding.Web.Areas.Admin.Controllers;

/// <summary>
/// Payment gateway, bank transfer and money-rule settings. The store password is write-only: it is encrypted
/// (Data Protection) on save and never sent back to the browser or written to the audit trail.
/// </summary>
[Area(AppConstants.Areas.Admin)]
[HasPermission(Permissions.Settings.Payment)]
public class PaymentSettingsController : Controller
{
    private const decimal GatewayHardCap = 500000m;

    private readonly ISiteSettings _settings;
    private readonly IPaymentService _payments;
    private readonly IAuditLogService _audit;
    private readonly ILocalizer _l;
    private readonly IConfiguration _config;

    public PaymentSettingsController(
        ISiteSettings settings, IPaymentService payments, IAuditLogService audit, ILocalizer localizer, IConfiguration config)
    {
        _settings = settings;
        _payments = payments;
        _audit = audit;
        _l = localizer;
        _config = config;
    }

    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken ct = default) =>
        View(await BuildViewModelAsync(await LoadFormAsync(ct), ct));

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Index(PaymentSettingsForm form, CancellationToken ct = default)
    {
        var values = Validate(form);
        if (!ModelState.IsValid)
        {
            form.NewStorePassword = null; // never echo
            return View(await BuildViewModelAsync(form, ct));
        }

        var before = (await _settings.GetAsync(ct)).Payment;
        var passwordChanged = false;
        try
        {
            await _settings.SaveAsync(values, ct);
            if (form.ClearStorePassword)
            {
                await _settings.SetSslCommerzStorePasswordAsync(null, ct);
                passwordChanged = true;
            }
            else if (!string.IsNullOrWhiteSpace(form.NewStorePassword))
            {
                await _settings.SetSslCommerzStorePasswordAsync(form.NewStorePassword.Trim(), ct);
                passwordChanged = true;
            }
        }
        catch (ArgumentException ex)
        {
            ModelState.AddModelError(string.Empty, ex.Message);
            form.NewStorePassword = null;
            return View(await BuildViewModelAsync(form, ct));
        }

        // Guard: going live (or enabling the gateway) needs both credentials.
        var after = (await _settings.GetAsync(ct)).Payment;
        if (after.GatewayEnabled && !after.GatewayConfigured)
            TempData["PaymentsError"] = _l["payments.settings.needCredentials"];

        // The audit entry records WHAT changed, never any credential value.
        await _audit.LogAsync("PaymentSettingsUpdated", "Setting", "payment", "Payment settings updated", new
        {
            mode = after.GatewayMode,
            gatewayEnabled = after.GatewayEnabled,
            modeChanged = before.IsLive != after.IsLive,
            storeIdChanged = !string.Equals(before.StoreId, after.StoreId, StringComparison.Ordinal),
            passwordChanged,
            capChanged = before.MaxGatewayAmount != after.MaxGatewayAmount
        });

        TempData["PaymentsSuccess"] = _l["shared.saved"];
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> TestConnection(CancellationToken ct = default)
    {
        var result = await _payments.TestConnectionAsync(ct);
        await _audit.LogAsync("PaymentGatewayTest", "Setting", "payment", result.Success ? "Gateway connection test passed" : "Gateway connection test failed");
        TempData[result.Success ? "PaymentsSuccess" : "PaymentsError"] = result.Message;
        return RedirectToAction(nameof(Index));
    }

    // ------------------------------------------------------------------------------------------------

    private async Task<PaymentSettingsForm> LoadFormAsync(CancellationToken ct)
    {
        var g = await _settings.GetGroupAsync(SettingKeys.Groups.Payment, ct);
        string S(string key) => g.TryGetValue(key, out var v) ? v : string.Empty;
        bool B(string key) => string.Equals(S(key), "true", StringComparison.OrdinalIgnoreCase);

        return new PaymentSettingsForm
        {
            GatewayEnabled = B(SettingKeys.Payment.GatewayEnabled),
            StoreId = S(SettingKeys.Payment.StoreId),
            Mode = string.Equals(S(SettingKeys.Payment.Mode), "live", StringComparison.OrdinalIgnoreCase) ? "live" : "sandbox",
            MaxGatewayAmount = S(SettingKeys.Payment.MaxGatewayAmount),
            MinGatewayAmount = S(SettingKeys.Payment.MinGatewayAmount),
            PaymentExpiryMinutes = S(SettingKeys.Payment.PaymentExpiryMinutes),
            BankEnabled = B(SettingKeys.Payment.BankEnabled),
            BankName = S(SettingKeys.Payment.BankName),
            BankAccountName = S(SettingKeys.Payment.BankAccountName),
            BankAccountNumber = S(SettingKeys.Payment.BankAccountNumber),
            BankBranch = S(SettingKeys.Payment.BankBranch),
            BankRouting = S(SettingKeys.Payment.BankRouting),
            BankSwift = S(SettingKeys.Payment.BankSwift),
            BankInstructionsEn = S(SettingKeys.Payment.BankInstructionsEn),
            BankInstructionsBn = S(SettingKeys.Payment.BankInstructionsBn),
            DepositPercent = S(SettingKeys.Payment.DepositPercent),
            ReservationHoldHours = S(SettingKeys.Payment.ReservationHoldHours),
            LateFeeFixed = S(SettingKeys.Payment.LateFeeFixed),
            LateFeePercent = S(SettingKeys.Payment.LateFeePercent),
            GraceDays = S(SettingKeys.Payment.GraceDays),
            ReminderDays = S(SettingKeys.Payment.ReminderDays),
            EmiTenures = S(SettingKeys.Payment.EmiTenures),
            GatewayEmiEnabled = B(SettingKeys.Payment.GatewayEmiEnabled)
        };
    }

    private async Task<PaymentSettingsForm> BuildViewModelAsync(PaymentSettingsForm form, CancellationToken ct)
    {
        var ps = (await _settings.GetAsync(ct)).Payment;
        var configured = _config["Payments:PublicBaseUrl"];
        var baseUrl = Uri.TryCreate(configured, UriKind.Absolute, out var cfg)
            ? cfg.GetLeftPart(UriPartial.Authority)
            : $"{Request.Scheme}://{Request.Host}";
        ViewBag.HasStorePassword = ps.HasStorePassword;
        ViewBag.GatewayConfigured = ps.GatewayConfigured;
        ViewBag.CallbackBase = baseUrl;
        return form;
    }

    /// <summary>Validates the posted form (server side) and returns the setting values to save.</summary>
    private Dictionary<string, string?> Validate(PaymentSettingsForm f)
    {
        var inv = CultureInfo.InvariantCulture;

        decimal Dec(string field, string? raw, decimal lo, decimal hi)
        {
            if (!decimal.TryParse((raw ?? "").Trim(), NumberStyles.Number, inv, out var v) || v < lo || v > hi)
            {
                ModelState.AddModelError(field, _l.Get("payments.settings.err.number", lo.ToString("0.##", inv), hi.ToString("0.##", inv)));
                return lo;
            }
            return v;
        }
        int Int(string field, string? raw, int lo, int hi)
        {
            if (!int.TryParse((raw ?? "").Trim(), NumberStyles.Integer, inv, out var v) || v < lo || v > hi)
            {
                ModelState.AddModelError(field, _l.Get("payments.settings.err.number", lo, hi));
                return lo;
            }
            return v;
        }
        string IntList(string field, string? raw, int lo, int hi)
        {
            var parts = (raw ?? "").Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var numbers = new SortedSet<int>();
            foreach (var part in parts)
            {
                if (!int.TryParse(part, NumberStyles.Integer, inv, out var n) || n < lo || n > hi)
                {
                    ModelState.AddModelError(field, _l.Get("payments.settings.err.list", lo, hi));
                    return string.Empty;
                }
                numbers.Add(n);
            }
            return string.Join(",", numbers);
        }

        var maxAmount = Dec(nameof(f.MaxGatewayAmount), f.MaxGatewayAmount, 10m, GatewayHardCap);
        var minAmount = Dec(nameof(f.MinGatewayAmount), f.MinGatewayAmount, 10m, GatewayHardCap);
        if (minAmount > maxAmount) ModelState.AddModelError(nameof(f.MinGatewayAmount), _l["payments.settings.err.minMax"]);
        var expiry = Int(nameof(f.PaymentExpiryMinutes), f.PaymentExpiryMinutes, 5, 1440);
        var deposit = Dec(nameof(f.DepositPercent), f.DepositPercent, 0m, 100m);
        var hold = Int(nameof(f.ReservationHoldHours), f.ReservationHoldHours, 1, 720);
        var lateFixed = Dec(nameof(f.LateFeeFixed), f.LateFeeFixed, 0m, 100000000m);
        var latePercent = Dec(nameof(f.LateFeePercent), f.LateFeePercent, 0m, 100m);
        var grace = Int(nameof(f.GraceDays), f.GraceDays, 0, 365);
        var reminders = IntList(nameof(f.ReminderDays), f.ReminderDays, 0, 60);
        var tenures = IntList(nameof(f.EmiTenures), f.EmiTenures, 1, 120);

        var mode = string.Equals(f.Mode, "live", StringComparison.OrdinalIgnoreCase) ? "live" : "sandbox";
        var storeId = (f.StoreId ?? string.Empty).Trim();
        if (storeId.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.' or '@')))
            ModelState.AddModelError(nameof(f.StoreId), _l["payments.settings.err.storeId"]);

        static string Flag(bool b) => b ? "true" : "false";
        static string Trim(string? s) => (s ?? string.Empty).Trim();

        return new Dictionary<string, string?>
        {
            [SettingKeys.Payment.GatewayEnabled] = Flag(f.GatewayEnabled),
            [SettingKeys.Payment.StoreId] = storeId,
            [SettingKeys.Payment.Mode] = mode,
            [SettingKeys.Payment.MaxGatewayAmount] = maxAmount.ToString("0.##", inv),
            [SettingKeys.Payment.MinGatewayAmount] = minAmount.ToString("0.##", inv),
            [SettingKeys.Payment.PaymentExpiryMinutes] = expiry.ToString(inv),
            [SettingKeys.Payment.BankEnabled] = Flag(f.BankEnabled),
            [SettingKeys.Payment.BankName] = Trim(f.BankName),
            [SettingKeys.Payment.BankAccountName] = Trim(f.BankAccountName),
            [SettingKeys.Payment.BankAccountNumber] = Trim(f.BankAccountNumber),
            [SettingKeys.Payment.BankBranch] = Trim(f.BankBranch),
            [SettingKeys.Payment.BankRouting] = Trim(f.BankRouting),
            [SettingKeys.Payment.BankSwift] = Trim(f.BankSwift),
            [SettingKeys.Payment.BankInstructionsEn] = Trim(f.BankInstructionsEn),
            [SettingKeys.Payment.BankInstructionsBn] = Trim(f.BankInstructionsBn),
            [SettingKeys.Payment.DepositPercent] = deposit.ToString("0.##", inv),
            [SettingKeys.Payment.ReservationHoldHours] = hold.ToString(inv),
            [SettingKeys.Payment.LateFeeFixed] = lateFixed.ToString("0.##", inv),
            [SettingKeys.Payment.LateFeePercent] = latePercent.ToString("0.##", inv),
            [SettingKeys.Payment.GraceDays] = grace.ToString(inv),
            [SettingKeys.Payment.ReminderDays] = reminders,
            [SettingKeys.Payment.EmiTenures] = tenures,
            [SettingKeys.Payment.GatewayEmiEnabled] = Flag(f.GatewayEmiEnabled)
        };
    }
}
