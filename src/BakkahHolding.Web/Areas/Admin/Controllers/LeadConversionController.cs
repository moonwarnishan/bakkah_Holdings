using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Web.Helpers;
using BakkahHolding.Web.Models.Leads.Insights;
using BakkahHolding.Web.Security;

namespace BakkahHolding.Web.Areas.Admin.Controllers;

/// <summary>
/// LM5 conversion of a lead into a Booking, a Lease or a Service request (permission leads.convert + the lead must be inside the
/// viewer's scope). The route value "id" is the lead id: /Admin/LeadConversion/Booking/{id}. The services do the real work and the
/// lead is marked Won and linked both ways; nothing is created when a service refuses.
/// </summary>
[Area(AppConstants.Areas.Admin)]
public class LeadConversionController : Controller
{
    private readonly ILeadService _leads;
    private readonly ILeadConversionService _conversion;
    private readonly ILeadConversionLookup _lookup;
    private readonly ILocalizer _l;
    private readonly IViewPermission _permission;

    public LeadConversionController(ILeadService leads, ILeadConversionService conversion, ILeadConversionLookup lookup, ILocalizer l, IViewPermission permission)
    {
        _permission = permission;
        _leads = leads;
        _conversion = conversion;
        _lookup = lookup;
        _l = l;
    }

    /// <summary>Conversion creates records of another module: its own permission is required on top of leads.convert.</summary>
    private IActionResult? Need(string permission) => _permission.Can(permission) ? null : Forbid();

    private string DetailsUrl(int leadId) => "/Admin/Leads/Details/" + leadId.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Loads the lead through the scope check; null (= 404) when it is missing, outside the scope, merged, or already closed / converted.</summary>
    private async Task<Lead?> LoadAsync(int id)
    {
        var scope = await this.GetLeadScopeAsync(HttpContext.RequestAborted);
        var lead = await _leads.GetAsync(id, scope, HttpContext.RequestAborted);
        return lead == null || lead.MergedIntoLeadId != null ? null : lead;
    }

    private IActionResult? Blocked(Lead lead)
    {
        if (lead.ConvertedBookingId != null || lead.ConvertedLeaseId != null || lead.ConvertedServiceRequestId != null)
        {
            TempData["Error"] = "leads.err.alreadyConverted";
            return Redirect(DetailsUrl(lead.Id));
        }
        if (lead.IsClosed || lead.AnonymizedAt != null)
        {
            TempData["Error"] = lead.AnonymizedAt != null ? "leads.insights.err.anonymized" : "leads.err.closed";
            return Redirect(DetailsUrl(lead.Id));
        }
        return null;
    }

    private string ErrorText(LeadConversionResult result)
    {
        var text = _l[result.ErrorKey ?? "leads.insights.err.serviceFailed"];
        return string.IsNullOrWhiteSpace(result.ServiceError) ? text : text + " " + result.ServiceError;
    }

    private async Task<LeadConvertPageModel<T>> PageAsync<T>(Lead lead, T form, IReadOnlyList<LeadConvertOption> options, string? error = null)
        where T : LeadConvertBase
    {
        form.LeadId = lead.Id;
        var scope = await this.GetLeadScopeAsync(HttpContext.RequestAborted);
        return new LeadConvertPageModel<T>
        {
            Form = form,
            Lead = lead,
            Options = options,
            Error = error,
            Account = await _lookup.PreviewAccountAsync(lead.Id, scope, HttpContext.RequestAborted)
        };
    }

    private IActionResult Done(LeadConversionResult result, int leadId, string successKey)
    {
        TempData["Success"] = successKey + "|" + (result.TargetReference ?? string.Empty);
        return Redirect(DetailsUrl(leadId));
    }

    // ------------------------------------------------------------------ booking

    [HttpGet]
    [HasPermission(Permissions.Leads.Convert)]
    public async Task<IActionResult> Booking(int id)
    {
        if (Need(Permissions.Bookings.Manage) is { } deny) return deny;
        var lead = await LoadAsync(id);
        if (lead == null) return NotFound();
        if (Blocked(lead) is { } blocked) return blocked;
        var options = await _lookup.GetBookablePropertiesAsync(lead.PropertyId, HttpContext.RequestAborted);
        return View(await PageAsync(lead, new LeadConvertBookingForm { PropertyId = lead.PropertyId ?? 0 }, options));
    }

    [HttpPost, ValidateAntiForgeryToken]
    [HasPermission(Permissions.Leads.Convert)]
    public async Task<IActionResult> Booking(int id, LeadConvertBookingForm form)
    {
        if (Need(Permissions.Bookings.Manage) is { } deny) return deny;
        var lead = await LoadAsync(id);
        if (lead == null) return NotFound();
        if (Blocked(lead) is { } blocked) return blocked;
        var scope = await this.GetLeadScopeAsync(HttpContext.RequestAborted);
        var options = await _lookup.GetBookablePropertiesAsync(form.PropertyId, HttpContext.RequestAborted);

        if (!ModelState.IsValid || form.PropertyId <= 0 || !Enum.IsDefined(form.PaymentMode))
            return View(await PageAsync(lead, form, options, _l["shared.error.validation"]));

        var result = await _conversion.ConvertToBookingAsync(
            new LeadConvertToBooking(id, form.PropertyId, form.PaymentMode, form.TenureMonths, form.DownPayment, form.Notes),
            form.CreateAccount, scope, this.CurrentUserId(), HttpContext.RequestAborted);
        return result.Success ? Done(result, id, "leads.insights.convert.bookingDone")
                              : View(await PageAsync(lead, form, options, ErrorText(result)));
    }

    // ------------------------------------------------------------------ lease

    [HttpGet]
    [HasPermission(Permissions.Leads.Convert)]
    public async Task<IActionResult> Lease(int id)
    {
        if (Need(Permissions.Leases.Manage) is { } deny) return deny;
        var lead = await LoadAsync(id);
        if (lead == null) return NotFound();
        if (Blocked(lead) is { } blocked) return blocked;
        var options = await _lookup.GetRentablePropertiesAsync(lead.PropertyId, HttpContext.RequestAborted);
        var form = new LeadConvertLeaseForm { PropertyId = lead.PropertyId ?? 0, StartDate = DateTime.Today };
        var preset = options.FirstOrDefault(o => o.Id == form.PropertyId);
        if (preset?.Amount is > 0) form.MonthlyRent = preset.Amount.Value;
        return View(await PageAsync(lead, form, options));
    }

    [HttpPost, ValidateAntiForgeryToken]
    [HasPermission(Permissions.Leads.Convert)]
    public async Task<IActionResult> Lease(int id, LeadConvertLeaseForm form)
    {
        if (Need(Permissions.Leases.Manage) is { } deny) return deny;
        var lead = await LoadAsync(id);
        if (lead == null) return NotFound();
        if (Blocked(lead) is { } blocked) return blocked;
        var scope = await this.GetLeadScopeAsync(HttpContext.RequestAborted);
        var options = await _lookup.GetRentablePropertiesAsync(form.PropertyId, HttpContext.RequestAborted);

        if (!ModelState.IsValid || form.PropertyId <= 0)
            return View(await PageAsync(lead, form, options, _l["shared.error.validation"]));

        var result = await _conversion.ConvertToLeaseAsync(
            new LeadConvertToLease(id, form.PropertyId, form.StartDate, form.EndDate, form.MonthlyRent, form.SecurityDeposit, form.DueDay, form.Notes),
            form.CreateAccount, scope, this.CurrentUserId(), HttpContext.RequestAborted);
        return result.Success ? Done(result, id, "leads.insights.convert.leaseDone")
                              : View(await PageAsync(lead, form, options, ErrorText(result)));
    }

    // ------------------------------------------------------------------ service request

    [HttpGet]
    [HasPermission(Permissions.Leads.Convert)]
    public async Task<IActionResult> ServiceRequest(int id)
    {
        if (Need(Permissions.Services.Requests) is { } deny) return deny;
        var lead = await LoadAsync(id);
        if (lead == null) return NotFound();
        if (Blocked(lead) is { } blocked) return blocked;
        var options = await _lookup.GetServiceItemsAsync(lead.ServiceItemId, HttpContext.RequestAborted);
        return View(await PageAsync(lead, new LeadConvertServiceForm { ServiceItemId = lead.ServiceItemId ?? 0, Address = lead.PreferredArea }, options));
    }

    [HttpPost, ValidateAntiForgeryToken]
    [HasPermission(Permissions.Leads.Convert)]
    public async Task<IActionResult> ServiceRequest(int id, LeadConvertServiceForm form)
    {
        if (Need(Permissions.Services.Requests) is { } deny) return deny;
        var lead = await LoadAsync(id);
        if (lead == null) return NotFound();
        if (Blocked(lead) is { } blocked) return blocked;
        var scope = await this.GetLeadScopeAsync(HttpContext.RequestAborted);
        var options = await _lookup.GetServiceItemsAsync(form.ServiceItemId, HttpContext.RequestAborted);

        if (!ModelState.IsValid || form.ServiceItemId <= 0)
            return View(await PageAsync(lead, form, options, _l["shared.error.validation"]));

        var result = await _conversion.ConvertToServiceRequestAsync(
            new LeadConvertToServiceRequest(id, form.ServiceItemId, form.Address, form.PreferredDate, form.Notes),
            form.CreateAccount, scope, this.CurrentUserId(), HttpContext.RequestAborted);
        return result.Success ? Done(result, id, "leads.insights.convert.serviceDone")
                              : View(await PageAsync(lead, form, options, ErrorText(result)));
    }
}
