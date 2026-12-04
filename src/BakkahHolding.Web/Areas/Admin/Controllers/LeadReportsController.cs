using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Web.Helpers;
using BakkahHolding.Web.Models.Leads.Insights;
using BakkahHolding.Web.Security;

namespace BakkahHolding.Web.Areas.Admin.Controllers;

/// <summary>
/// LM5 lead reports. Every service call receives the viewer's LeadScope, so the numbers, the filter dropdowns and the charts only ever
/// describe leads the user may see (own / team / all). Read-only: GET actions only.
/// </summary>
[Area(AppConstants.Areas.Admin)]
public class LeadReportsController : Controller
{
    private readonly ILeadReportService _reports;
    private readonly ILeadReportLookupService _lookups;

    public LeadReportsController(ILeadReportService reports, ILeadReportLookupService lookups)
    {
        _reports = reports;
        _lookups = lookups;
    }

    private async Task<(LeadReportFilter Filter, LeadScope Scope)> PrepareAsync<T>(T model, LeadReportFilterInput input, string tab, string? dimension = null)
        where T : LeadReportPageModel
    {
        input.Normalize();
        var scope = await this.GetLeadScopeAsync(HttpContext.RequestAborted);
        model.Filter = input;
        model.Options = await _lookups.GetFilterOptionsAsync(scope, HttpContext.RequestAborted);
        model.Tab = tab;
        model.Dimension = dimension;
        model.ScopeLevel = scope.Level;
        return (input.ToFilter(), scope);
    }

    [HttpGet]
    [HasPermission(Permissions.Leads.Reports)]
    public async Task<IActionResult> Index(LeadReportFilterInput filter)
    {
        var model = new LeadReportOverviewModel();
        var (f, scope) = await PrepareAsync(model, filter, "overview");
        var ct = HttpContext.RequestAborted;
        model.Kpis = await _reports.GetSummaryAsync(f, scope, ct);
        model.Funnel = await _reports.GetFunnelAsync(f, scope, ct);
        return View(model);
    }

    [HttpGet]
    [HasPermission(Permissions.Leads.Reports)]
    public async Task<IActionResult> Conversion(LeadReportFilterInput filter, LeadReportDimension dimension = LeadReportDimension.Source)
    {
        if (!Enum.IsDefined(dimension)) dimension = LeadReportDimension.Source;
        var model = new LeadReportConversionModel { DimensionKind = dimension };
        var (f, scope) = await PrepareAsync(model, filter, "conversion", dimension.ToString());
        model.Rows = await _reports.GetConversionAsync(dimension, f, scope, HttpContext.RequestAborted);
        return View(model);
    }

    [HttpGet]
    [HasPermission(Permissions.Leads.Reports)]
    public async Task<IActionResult> ResponseTime(LeadReportFilterInput filter)
    {
        var model = new LeadReportResponseModel();
        var (f, scope) = await PrepareAsync(model, filter, "response");
        model.Summary = await _reports.GetResponseTimeAsync(f, scope, HttpContext.RequestAborted);
        return View(model);
    }

    [HttpGet]
    [HasPermission(Permissions.Leads.Reports)]
    public async Task<IActionResult> LostReasons(LeadReportFilterInput filter)
    {
        var model = new LeadReportLostModel();
        var (f, scope) = await PrepareAsync(model, filter, "lost");
        model.Rows = await _reports.GetLostReasonsAsync(f, scope, HttpContext.RequestAborted);
        return View(model);
    }

    [HttpGet]
    [HasPermission(Permissions.Leads.Reports)]
    public async Task<IActionResult> Aging(LeadReportFilterInput filter)
    {
        var model = new LeadReportAgingModel();
        var (f, scope) = await PrepareAsync(model, filter, "aging");
        model.Buckets = await _reports.GetAgingAsync(f, scope, HttpContext.RequestAborted);
        return View(model);
    }

    [HttpGet]
    [HasPermission(Permissions.Leads.Reports)]
    public async Task<IActionResult> Forecast(LeadReportFilterInput filter)
    {
        var model = new LeadReportForecastModel();
        var (f, scope) = await PrepareAsync(model, filter, "forecast");
        model.Rows = await _reports.GetForecastAsync(f, scope, HttpContext.RequestAborted);
        return View(model);
    }
}
