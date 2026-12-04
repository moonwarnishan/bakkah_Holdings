using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Infrastructure.Services.Leads.Capture;
using BakkahHolding.Web.Helpers;
using BakkahHolding.Web.Security;
using BakkahHolding.Web.ViewModels.Leads;

namespace BakkahHolding.Web.Areas.Admin.Controllers;

/// <summary>
/// LM1: CSV import (upload, column mapping, validation report) and scoped CSV export. Every imported row goes through
/// ILeadService.CreateOrMergeAsync (duplicates, also inside the file, merge automatically). The uploaded file is kept in a private
/// folder (App_Data, outside wwwroot) under a random token that only belongs to the uploader, and deleted after the import.
/// </summary>
[Area(AppConstants.Areas.Admin)]
public class LeadImportController : Controller
{
    private const long MaxUploadBytes = 5 * 1024 * 1024;
    private static readonly Regex TokenPattern = new("^[a-f0-9]{32}$", RegexOptions.Compiled);
    private static readonly Regex UserPattern = new("^[A-Za-z0-9-]{1,64}$", RegexOptions.Compiled);
    private static readonly string[] AllowedTypes = { "text/csv", "application/vnd.ms-excel", "text/plain", "application/csv", "application/octet-stream" };

    private readonly ILeadImportExportService _import;
    private readonly ILeadLookupService _lookups;
    private readonly ILeadSettingsService _settings;
    private readonly IWebHostEnvironment _env;
    private readonly ILocalizer _l;
    private readonly ILogger<LeadImportController> _log;
    private readonly IViewPermission _permission;

    public LeadImportController(ILeadImportExportService import, ILeadLookupService lookups, ILeadSettingsService settings,
        IWebHostEnvironment env, ILocalizer l, ILogger<LeadImportController> log, IViewPermission permission)
    {
        _permission = permission;
        _import = import;
        _lookups = lookups;
        _settings = settings;
        _env = env;
        _l = l;
        _log = log;
    }

    [HttpGet, HasPermission(Permissions.Leads.Import)]
    public async Task<IActionResult> Index()
    {
        CleanOldFiles(StorageFolder());
        var s = await _settings.GetAsync(HttpContext.RequestAborted);
        return View(new LeadImportIndexPage { MaxRows = s.ImportMaxRows, Fields = _import.ImportFields });
    }

    [HttpGet, HasPermission(Permissions.Leads.Import)]
    public IActionResult Template() { CleanOldFiles(StorageFolder()); return TemplateFile(); }
    private IActionResult TemplateFile() =>
        File(_import.GetImportTemplate(), "text/csv; charset=utf-8", "lead-import-template.csv");

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.Leads.Import)]
    [RequestSizeLimit(MaxUploadBytes + 64 * 1024)]
    public async Task<IActionResult> Preview(IFormFile? file)
    {
        if (file == null || file.Length == 0) return Fail("leads.err.invalidFile");
        if (file.Length > MaxUploadBytes) return Fail("leads.err.importTooLarge");
        var extension = Path.GetExtension(file.FileName ?? string.Empty);
        if (!string.Equals(extension, ".csv", StringComparison.OrdinalIgnoreCase) && !string.Equals(extension, ".txt", StringComparison.OrdinalIgnoreCase))
            return Fail("leads.err.invalidFile");
        if (!AllowedTypes.Contains((file.ContentType ?? string.Empty).Split(';')[0].Trim(), StringComparer.OrdinalIgnoreCase))
            return Fail("leads.err.invalidFile");

        var user = this.CurrentUserId();
        if (!UserPattern.IsMatch(user)) return Forbid();

        var folder = StorageFolder();
        Directory.CreateDirectory(folder);
        CleanOldFiles(folder);

        var token = Guid.NewGuid().ToString("N");
        var path = PathFor(folder, user, token);
        await using (var target = System.IO.File.Create(path))
            await file.CopyToAsync(target, HttpContext.RequestAborted);

        try
        {
            await using var stream = System.IO.File.OpenRead(path);
            var preview = await _import.PreviewAsync(stream, HttpContext.RequestAborted);
            var s = await _settings.GetAsync(HttpContext.RequestAborted);
            var sources = (await _lookups.GetSourcesAsync(false, HttpContext.RequestAborted))
                .Where(x => x.IsActive).OrderBy(x => x.SortOrder).Select(x => (x.Code, x.Name(_l.Language))).ToList();

            return View("Preview", new LeadImportPreviewPage
            {
                Token = token,
                FileName = Path.GetFileName(file.FileName ?? "leads.csv"),
                TotalRows = preview.TotalRows,
                Headers = preview.Headers,
                SampleRows = preview.SampleRows,
                Fields = _import.ImportFields,
                SuggestedMap = preview.SuggestedMap,
                Sources = sources,
                MaxRows = s.ImportMaxRows
            });
        }
        catch (LeadImportException ex)
        {
            DeleteQuietly(path);
            return Fail(ex.ErrorKey);
        }
    }

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.Leads.Import)]
    public async Task<IActionResult> Import(string token, string? sourceCode)
    {
        CleanOldFiles(StorageFolder());
        var user = this.CurrentUserId();
        if (!TokenPattern.IsMatch(token ?? string.Empty) || !UserPattern.IsMatch(user)) return Fail("leads.err.invalidFile");

        var path = PathFor(StorageFolder(), user, token!);
        if (!System.IO.File.Exists(path)) return Fail("leads.capture.err.importExpired");

        // Column mapping arrives as map_<field> = column index (empty / -1 = not mapped).
        var map = new Dictionary<string, int>();
        foreach (var field in _import.ImportFields)
        {
            var raw = Request.Form["map_" + field].ToString();
            if (int.TryParse(raw, out var index) && index >= 0 && index < 500) map[field] = index;
        }

        try
        {
            await using var stream = System.IO.File.OpenRead(path);
            var scope = await this.GetLeadScopeAsync(HttpContext.RequestAborted);
            var result = await _import.ImportAsync(stream, new LeadImportColumnMap(map), sourceCode ?? LeadSourceCodes.CsvImport, user, HttpContext.RequestAborted,
                allowOwnerColumn: _permission.Can(Permissions.Leads.Assign), hideMergeOutcome: scope.Level != LeadScopeLevel.All);
            DeleteQuietly(path);
            return View("Result", new LeadImportResultPage { Result = result });
        }
        catch (LeadImportException ex)
        {
            // The preview page is gone after this redirect, so the uploaded file (customer PII) is removed on every exit path.
            DeleteQuietly(path);
            return RedirectToAction(nameof(Index)).WithError(this, ex.ErrorKey);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogError("Lead import failed: {Type}", ex.GetType().Name);
            DeleteQuietly(path);
            return Fail("leads.err.saveConflict");
        }
    }

    /// <summary>CSV of the leads matching the filter, only inside the caller's visibility scope.</summary>
    [HttpGet, HasPermission(Permissions.Leads.Export)]
    public async Task<IActionResult> Export([FromQuery] LeadSearchQuery query)
    {
        var scope = await this.GetLeadScopeAsync(HttpContext.RequestAborted);
        var bytes = await _import.ExportAsync(query ?? new LeadSearchQuery(), scope, this.CurrentUserId(), HttpContext.RequestAborted);
        return File(bytes, "text/csv; charset=utf-8", "leads-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmm") + ".csv");
    }

    private IActionResult Fail(string errorKey)
    {
        TempData["Error"] = errorKey;
        return RedirectToAction(nameof(Index));
    }

    private string StorageFolder() => Path.Combine(_env.ContentRootPath, "App_Data", "lead-imports");

    /// <summary>The token is validated against a strict pattern and the user id against another, so no path can be built from input.</summary>
    private static string PathFor(string folder, string userId, string token) => Path.Combine(folder, userId + "__" + token + ".csv");

    private static void CleanOldFiles(string folder)
    {
        try
        {
            foreach (var f in Directory.EnumerateFiles(folder, "*__*.csv"))
                if (System.IO.File.GetLastWriteTimeUtc(f) < DateTime.UtcNow.AddHours(-1)) System.IO.File.Delete(f);
        }
        catch (IOException) { /* cleaning is best effort */ }
        catch (UnauthorizedAccessException) { /* cleaning is best effort */ }
    }

    private static void DeleteQuietly(string path)
    {
        try { System.IO.File.Delete(path); }
        catch (IOException) { /* the hourly cleanup removes it */ }
        catch (UnauthorizedAccessException) { /* the hourly cleanup removes it */ }
    }
}

internal static class LeadImportControllerExtensions
{
    public static IActionResult WithError(this IActionResult result, Controller controller, string errorKey)
    {
        controller.TempData["Error"] = errorKey;
        return result;
    }
}
