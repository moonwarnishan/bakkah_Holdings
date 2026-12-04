using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Application.Services.Leads;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Infrastructure.Data;

namespace BakkahHolding.Infrastructure.Services.Leads.Capture;

/// <summary>
/// CSV import / export of leads (LM1). Import: UTF-8, size and row caps, column mapping, validation report; EVERY row goes through
/// ILeadService.CreateOrMergeAsync so duplicates (also inside the file) merge automatically. Export: only leads inside the caller's
/// scope, cells guarded against spreadsheet formulas, audited.
/// </summary>
public sealed class LeadImportExportService : ILeadImportExportService
{
    private const int MaxExportRows = 50_000;
    private const int MaxErrorsReported = 200;

    public static readonly string[] Fields =
        { "name", "phone", "email", "message", "source", "interest", "property", "project", "area", "budgetMin", "budgetMax", "language", "ownerEmail", "tags" };

    // header text (letters and digits only, lower-case) -> field
    private static readonly Dictionary<string, string> Synonyms = BuildSynonyms();

    private readonly ApplicationDbContext _db;
    private readonly ILeadService _leads;
    private readonly ILeadSettingsService _settings;
    private readonly IAuditLogService _audit;
    private readonly IServiceProvider _sp;
    private readonly ILogger<LeadImportExportService> _log;

    public LeadImportExportService(ApplicationDbContext db, ILeadService leads, ILeadSettingsService settings,
        IAuditLogService audit, IServiceProvider sp, ILogger<LeadImportExportService> log)
    {
        _db = db;
        _leads = leads;
        _settings = settings;
        _audit = audit;
        _sp = sp;
        _log = log;
    }

    public IReadOnlyList<string> ImportFields => Fields;

    public byte[] GetImportTemplate()
    {
        var bytes = Encoding.UTF8.GetBytes(string.Join(",", Fields) + "\r\n");
        return Encoding.UTF8.GetPreamble().Concat(bytes).ToArray();
    }

    // ------------------------------------------------------------------ preview

    public async Task<LeadImportPreview> PreviewAsync(Stream csv, CancellationToken ct = default)
    {
        var settings = await _settings.GetAsync(ct);
        var rows = LeadCsv.Read(csv, Math.Max(1, settings.ImportMaxRows));
        var headers = rows[0].Select(h => LeadMarkers.Cut(h, 100) ?? string.Empty).ToList();
        var sample = rows.Skip(1).Take(10).Select(r => (IReadOnlyList<string>)r.Select(c => LeadMarkers.Cut(c, 200) ?? string.Empty).ToList()).ToList();

        var map = new Dictionary<string, int>();
        for (var i = 0; i < headers.Count; i++)
        {
            var key = Key(headers[i]);
            if (Synonyms.TryGetValue(key, out var field) && !map.ContainsKey(field)) map[field] = i;
        }
        return new LeadImportPreview(headers, sample, rows.Count - 1, map);
    }

    // ------------------------------------------------------------------ import

    public async Task<LeadImportResult> ImportAsync(Stream csv, LeadImportColumnMap map, string defaultSourceCode, string actorUserId, CancellationToken ct = default,
        bool allowOwnerColumn = true, bool hideMergeOutcome = false)
    {
        var settings = await _settings.GetAsync(ct);
        var rows = LeadCsv.Read(csv, Math.Max(1, settings.ImportMaxRows));

        var fieldMap = map.FieldToColumnIndex
            .Where(kv => Fields.Contains(kv.Key) && kv.Value >= 0)
            .ToDictionary(kv => kv.Key, kv => kv.Value);
        if (!fieldMap.ContainsKey("phone") && !fieldMap.ContainsKey("email")) throw new LeadImportException("leads.capture.err.importNeedContact");

        var batchId = Guid.NewGuid().ToString("N");
        string? Get(string[] row, string field) =>
            fieldMap.TryGetValue(field, out var idx) && idx < row.Length ? (string.IsNullOrWhiteSpace(row[idx]) ? null : row[idx].Trim()) : null;

        // lookups, resolved once for the whole file
        var sources = await _db.LeadSources.AsNoTracking().Where(s => s.IsActive).ToListAsync(ct);
        var sourceByKey = new Dictionary<string, LeadSource>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in sources)
        {
            sourceByKey[s.Code] = s;
            sourceByKey[s.NameEn] = s;
            if (!string.IsNullOrWhiteSpace(s.NameBn)) sourceByKey[s.NameBn!] = s;
        }
        var defaultSource = sourceByKey.TryGetValue(defaultSourceCode ?? string.Empty, out var ds) ? ds
            : sourceByKey.TryGetValue(LeadSourceCodes.CsvImport, out var csvSrc) ? csvSrc : null;
        if (defaultSource == null) throw new LeadImportException("leads.capture.err.noSource");

        var dataRows = rows.Skip(1).ToList();
        var propertyIds = await ResolveAsync(dataRows, fieldMap, "property",
            async ids => (await _db.Properties.AsNoTracking().Where(p => ids.Contains(p.Id)).Select(p => new { p.Id, p.Title }).ToListAsync(ct)).Select(p => (p.Id, p.Title)).ToList(),
            async titles => (await _db.Properties.AsNoTracking().Where(p => titles.Contains(p.Title)).Select(p => new { p.Id, p.Title }).ToListAsync(ct)).Select(p => (p.Id, p.Title)).ToList());
        var projectIds = await ResolveAsync(dataRows, fieldMap, "project",
            async ids => (await _db.Projects.AsNoTracking().Where(p => ids.Contains(p.Id)).Select(p => new { p.Id, p.Title }).ToListAsync(ct)).Select(p => (p.Id, p.Title)).ToList(),
            async titles => (await _db.Projects.AsNoTracking().Where(p => titles.Contains(p.Title)).Select(p => new { p.Id, p.Title }).ToListAsync(ct)).Select(p => (p.Id, p.Title)).ToList());
        // Choosing an owner is an assignment: it needs leads.assign (the column is ignored otherwise).
        if (!allowOwnerColumn) fieldMap.Remove("ownerEmail");
        var owners = await ResolveOwnersAsync(dataRows, fieldMap, ct);
        var tags = await _db.LeadTags.AsNoTracking().Where(t => t.IsActive).ToListAsync(ct);
        var tagByName = tags.ToDictionary(t => t.NameEn.ToLowerInvariant(), t => t.Id, StringComparer.OrdinalIgnoreCase);
        foreach (var t in tags.Where(t => !string.IsNullOrWhiteSpace(t.NameBn))) tagByName[t.NameBn!.ToLowerInvariant()] = t.Id;

        int created = 0, merged = 0, rejected = 0;
        var errors = new List<LeadImportRowError>();
        void AddError(int rowNo, string key, string? detail)
        {
            if (errors.Count < MaxErrorsReported) errors.Add(new LeadImportRowError(rowNo, key, detail));
        }

        for (var i = 0; i < dataRows.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var row = dataRows[i];
            var rowNo = i + 2; // spreadsheet row number (header is row 1)

            try
            {
                var sourceText = Get(row, "source");
                LeadSource? rowSource = null;
                if (sourceText != null && !sourceByKey.TryGetValue(sourceText, out rowSource)) AddError(rowNo, "leads.capture.err.importUnknownSource", Short(sourceText));

                var interest = LeadInterestType.Unknown;
                var interestText = Get(row, "interest");
                if (interestText != null && !TryParseInterest(interestText, out interest))
                {
                    interest = LeadInterestType.Unknown;
                    AddError(rowNo, "leads.capture.err.importUnknownInterest", Short(interestText));
                }

                int? propertyId = null, projectId = null;
                var propertyText = Get(row, "property");
                if (propertyText != null && !propertyIds.TryGetValue(propertyText, out var pid)) AddError(rowNo, "leads.capture.err.importUnknownProperty", Short(propertyText));
                else if (propertyText != null) propertyId = propertyIds[propertyText];
                var projectText = Get(row, "project");
                if (projectText != null && !projectIds.TryGetValue(projectText, out var prid)) AddError(rowNo, "leads.capture.err.importUnknownProject", Short(projectText));
                else if (projectText != null) projectId = projectIds[projectText];

                string? ownerId = null;
                var ownerText = Get(row, "ownerEmail");
                if (ownerText != null)
                {
                    if (owners.TryGetValue(ownerText.ToUpperInvariant(), out var oid)) ownerId = oid;
                    else AddError(rowNo, "leads.capture.err.importUnknownOwner", Short(ownerText));
                }

                var budgetMin = ParseMoney(Get(row, "budgetMin"));
                var budgetMax = ParseMoney(Get(row, "budgetMax"));
                var language = Get(row, "language");

                var submission = new LeadSubmission
                {
                    Name = Get(row, "name"),
                    Phone = Get(row, "phone"),
                    Email = Get(row, "email"),
                    Message = Get(row, "message"),
                    SourceCode = (rowSource ?? defaultSource).Code,
                    FormKey = "csv-import",
                    InterestType = interest,
                    PropertyId = propertyId,
                    ProjectId = projectId,
                    PreferredArea = Get(row, "area"),
                    BudgetMin = budgetMin,
                    BudgetMax = budgetMax,
                    PreferredLanguage = language != null && (language.StartsWith("bn", StringComparison.OrdinalIgnoreCase) || language.StartsWith("ban", StringComparison.OrdinalIgnoreCase) || language.StartsWith("beng", StringComparison.OrdinalIgnoreCase)) ? "bn" : "en",
                    ImportBatchId = batchId,
                    ActorUserId = actorUserId,
                    OwnerUserId = ownerId,
                    SuppressNotifications = true
                };

                var result = await _leads.CreateOrMergeAsync(submission, ct);
                if (result.Outcome == LeadSubmitOutcome.Rejected)
                {
                    rejected++;
                    AddError(rowNo, result.ErrorKey ?? "leads.err.noContact", null);
                    continue;
                }
                if (result.WasDuplicate) merged++; else created++;

                var tagText = Get(row, "tags");
                if (tagText != null && result.LeadId.HasValue)
                    await ApplyTagsAsync(result.LeadId.Value, tagText, tagByName, rowNo, actorUserId, AddError, ct);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                _db.ChangeTracker.Clear();
                rejected++;
                _log.LogWarning("Lead import row {Row} failed: {Type}", rowNo, ex.GetType().Name);
                AddError(rowNo, "leads.err.saveConflict", null);
            }
        }

        await _audit.LogAsync("LeadImport", "Lead", batchId, $"Lead import: {created} created, {merged} merged as duplicate, {rejected} rejected");
        if (hideMergeOutcome) { created += merged; merged = 0; }
        return new LeadImportResult(created, merged, rejected, batchId, errors);
    }

    private async Task ApplyTagsAsync(int leadId, string text, Dictionary<string, int> tagByName, int rowNo, string actor,
        Action<int, string, string?> addError, CancellationToken ct)
    {
        var wanted = new HashSet<int>();
        foreach (var part in text.Split(new[] { ',', ';', '|' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (tagByName.TryGetValue(part, out var tagId)) wanted.Add(tagId);
            else addError(rowNo, "leads.capture.err.importUnknownTag", Short(part));
        }
        if (wanted.Count == 0) return;
        var have = (await _db.LeadTagMaps.Where(m => m.LeadId == leadId).Select(m => m.TagId).ToListAsync(ct)).ToHashSet();
        foreach (var id in wanted.Where(have.Add))
            _db.LeadTagMaps.Add(new LeadTagMap { LeadId = leadId, TagId = id, CreatedByUserId = actor });
        await _db.SaveChangesAsync(ct);
    }

    private static async Task<Dictionary<string, int>> ResolveAsync(List<string[]> rows, Dictionary<string, int> map, string field,
        Func<List<int>, Task<List<(int Id, string Title)>>> byIds, Func<List<string>, Task<List<(int Id, string Title)>>> byTitles)
    {
        var result = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        if (!map.TryGetValue(field, out var idx)) return result;
        var texts = rows.Where(r => idx < r.Length && !string.IsNullOrWhiteSpace(r[idx])).Select(r => r[idx].Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (texts.Count == 0) return result;

        var numeric = new List<int>();
        var titles = new List<string>();
        foreach (var t in texts)
        {
            if (int.TryParse(t, NumberStyles.None, CultureInfo.InvariantCulture, out var n)) numeric.Add(n);
            else titles.Add(t);
        }

        var found = new List<(int Id, string Title)>();
        if (numeric.Count > 0) found.AddRange(await byIds(numeric));
        if (titles.Count > 0) found.AddRange(await byTitles(titles));
        foreach (var f in found)
        {
            result[f.Id.ToString(CultureInfo.InvariantCulture)] = f.Id;
            result[f.Title] = f.Id;
        }
        return result;
    }

    private async Task<Dictionary<string, string>> ResolveOwnersAsync(List<string[]> rows, Dictionary<string, int> map, CancellationToken ct)
    {
        var result = new Dictionary<string, string>();
        if (!map.TryGetValue("ownerEmail", out var idx)) return result;
        var emails = rows.Where(r => idx < r.Length && !string.IsNullOrWhiteSpace(r[idx])).Select(r => r[idx].Trim().ToUpperInvariant()).Distinct().ToList();
        if (emails.Count == 0) return result;

        var users = await _db.Users.AsNoTracking().Where(u => u.IsActive && u.NormalizedEmail != null && emails.Contains(u.NormalizedEmail))
            .Select(u => new { u.Id, u.NormalizedEmail }).ToListAsync(ct);

        // Only people who may own leads (leads.view.own + leads.edit) when the assignment module can tell us.
        HashSet<string>? assignable = null;
        var assign = _sp.GetService<ILeadAssignmentService>();
        if (assign != null)
        {
            try { assignable = (await assign.GetAssignableUsersAsync(ct)).Select(a => a.UserId).ToHashSet(); }
            catch (Exception ex) when (ex is not OperationCanceledException) { _log.LogWarning("Assignable users lookup failed: {Type}", ex.GetType().Name); }
        }
        foreach (var u in users)
            if (assignable == null || assignable.Contains(u.Id)) result[u.NormalizedEmail!] = u.Id;
        return result;
    }

    // ------------------------------------------------------------------ export

    public async Task<byte[]> ExportAsync(LeadSearchQuery filter, LeadScope scope, string actorUserId, CancellationToken ct = default)
    {
        var sb = new StringBuilder();
        sb.Append(string.Join(",", new[]
        {
            "reference", "name", "phone", "email", "alternatePhone", "source", "stage", "owner", "interest", "property", "project", "service",
            "budgetMin", "budgetMax", "area", "temperature", "score", "createdUtc", "lastActivityUtc", "message", "utmSource", "utmMedium", "utmCampaign", "tags", "duplicates"
        })).Append("\r\n");

        var count = 0;
        if (scope.Level != LeadScopeLevel.None)
        {
            var settings = await _settings.GetAsync(ct);
            var ids = await LeadQueryBuilder.Filter(_db, _db.Leads.AsNoTracking(), filter, scope, settings, DateTime.UtcNow)
                .OrderBy(l => l.Id).Select(l => l.Id).Take(MaxExportRows).ToListAsync(ct);

            foreach (var chunk in ids.Chunk(500))
            {
                var part = chunk.ToList();
                // The scope is applied again on the chunk query: no id from anywhere else can leak a lead.
                var rows = await LeadScopeFilter.Apply(_db.Leads.AsNoTracking(), scope)
                    .Where(l => part.Contains(l.Id)).OrderBy(l => l.Id)
                    .Select(l => new
                    {
                        l.ReferenceNo, l.Name, l.Phone, l.Email, l.AlternatePhone,
                        Source = l.Source!.NameEn, Stage = l.Stage!.NameEn,
                        Owner = _db.Users.Where(u => u.Id == l.OwnerUserId).Select(u => u.FirstName + " " + u.LastName).FirstOrDefault(),
                        l.InterestType, Property = l.Property!.Title, Project = l.Project!.Title, Service = l.ServiceItem!.NameEn,
                        l.BudgetMin, l.BudgetMax, l.PreferredArea, l.Temperature, l.Score, l.CreatedAt, l.LastActivityAt, l.Message,
                        l.UtmSource, l.UtmMedium, l.UtmCampaign, l.DuplicateCount,
                        Tags = l.TagMaps.Where(m => !m.Tag!.IsDeleted).Select(m => m.Tag!.NameEn).ToList()
                    }).ToListAsync(ct);

                foreach (var r in rows)
                {
                    sb.Append(string.Join(",", new[]
                    {
                        LeadCsv.Cell(r.ReferenceNo), LeadCsv.Cell(r.Name), LeadCsv.Cell(r.Phone), LeadCsv.Cell(r.Email), LeadCsv.Cell(r.AlternatePhone),
                        LeadCsv.Cell(r.Source), LeadCsv.Cell(r.Stage), LeadCsv.Cell(r.Owner?.Trim()), LeadCsv.Cell(r.InterestType.ToString()),
                        LeadCsv.Cell(r.Property), LeadCsv.Cell(r.Project), LeadCsv.Cell(r.Service),
                        Num(r.BudgetMin), Num(r.BudgetMax), LeadCsv.Cell(r.PreferredArea), LeadCsv.Cell(r.Temperature.ToString()),
                        r.Score.ToString(CultureInfo.InvariantCulture),
                        r.CreatedAt.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture), r.LastActivityAt.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
                        LeadCsv.Cell(r.Message), LeadCsv.Cell(r.UtmSource), LeadCsv.Cell(r.UtmMedium), LeadCsv.Cell(r.UtmCampaign),
                        LeadCsv.Cell(string.Join("; ", r.Tags)), r.DuplicateCount.ToString(CultureInfo.InvariantCulture)
                    })).Append("\r\n");
                    count++;
                }
            }
        }

        await _audit.LogAsync("LeadExport", "Lead", null, $"Lead export: {count} rows ({scope.Level} scope)");
        return Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
    }

    // ------------------------------------------------------------------ helpers

    private static string Num(decimal? v) => v.HasValue ? v.Value.ToString("0.##", CultureInfo.InvariantCulture) : string.Empty;

    private static string Short(string s) => s.Length <= 60 ? s : s[..60];

    private static decimal? ParseMoney(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var sb = new StringBuilder();
        foreach (var c in text)
        {
            if (c >= '0' && c <= '9') sb.Append(c);
            else if (c >= '০' && c <= '৯') sb.Append((char)('0' + (c - '০')));
            else if (c == '.') sb.Append('.');
        }
        return decimal.TryParse(sb.ToString(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var v) && v >= 0 && v < 1_000_000_000_000m ? v : null;
    }

    private static string Key(string header)
    {
        var sb = new StringBuilder();
        foreach (var c in header) if (char.IsLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
        return sb.ToString();
    }

    private static bool TryParseInterest(string text, out LeadInterestType interest)
    {
        var k = Key(text);
        interest = k switch
        {
            "buy" or "buyproperty" or "buyaproperty" or "sale" or "purchase" => LeadInterestType.BuyProperty,
            "rent" or "rentproperty" or "rentaproperty" or "lease" => LeadInterestType.RentProperty,
            "project" => LeadInterestType.Project,
            "service" => LeadInterestType.Service,
            "consultation" or "consult" => LeadInterestType.Consultation,
            "general" or "generalenquiry" or "inquiry" or "enquiry" => LeadInterestType.General,
            "newsletter" => LeadInterestType.Newsletter,
            "unknown" or "notspecified" => LeadInterestType.Unknown,
            _ => (LeadInterestType)(-1)
        };
        return (int)interest >= 0;
    }

    private static Dictionary<string, string> BuildSynonyms()
    {
        var d = new Dictionary<string, string>();
        void Add(string field, params string[] keys) { foreach (var k in keys) d[k] = field; }
        Add("name", "name", "fullname", "customername", "contactname", "clientname", "leadname", "নাম");
        Add("phone", "phone", "mobile", "tel", "telephone", "phonenumber", "mobilenumber", "cell", "contactnumber", "whatsapp", "ফোন", "মোবাইল");
        Add("email", "email", "emailaddress", "mail", "ইমেইল");
        Add("message", "message", "notes", "note", "comment", "comments", "inquiry", "enquiry", "requirement", "remarks", "বার্তা");
        Add("source", "source", "leadsource", "channel", "উৎস");
        Add("interest", "interest", "interesttype", "lookingfor", "need");
        Add("property", "property", "propertyid", "propertyref", "propertytitle", "listing");
        Add("project", "project", "projectid", "projecttitle");
        Add("area", "area", "location", "preferredarea", "city", "locality");
        Add("budgetMin", "budgetmin", "minbudget", "budget", "budgetfrom", "minprice");
        Add("budgetMax", "budgetmax", "maxbudget", "budgetto", "maxprice");
        Add("language", "language", "lang", "preferredlanguage");
        Add("ownerEmail", "owneremail", "owner", "assignedto", "agent", "agentemail", "salesperson");
        Add("tags", "tags", "tag", "labels");
        return d;
    }
}
