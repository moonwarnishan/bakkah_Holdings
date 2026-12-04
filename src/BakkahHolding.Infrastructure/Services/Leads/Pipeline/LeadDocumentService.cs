using System.Text;
using Microsoft.EntityFrameworkCore;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Application.Services.Leads;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Infrastructure.Data;

namespace BakkahHolding.Infrastructure.Services.Leads.Pipeline;

/// <summary>
/// LM2: documents attached to a lead. Every method takes the viewer's LeadScope and resolves the lead through
/// LeadScopeFilter first, so a document of a lead outside the scope behaves like a missing document (no IDOR).
/// Files live in LeadDocumentStorage (private folder, random names); rows are soft deleted.
/// </summary>
public sealed class LeadDocumentService
{
    private readonly ApplicationDbContext _db;
    private readonly LeadDocumentStorage _storage;
    private readonly ILeadActivityService _activity;
    private readonly IAuditLogService _audit;

    public LeadDocumentService(ApplicationDbContext db, LeadDocumentStorage storage, ILeadActivityService activity, IAuditLogService audit)
    {
        _db = db;
        _storage = storage;
        _activity = activity;
        _audit = audit;
    }

    private IQueryable<int> VisibleLeadIds(LeadScope scope) =>
        LeadScopeFilter.Apply(_db.Leads.AsNoTracking(), scope).Select(l => l.Id);

    public async Task<IReadOnlyList<LeadDocument>> ListAsync(int leadId, LeadScope scope, CancellationToken ct = default)
    {
        if (!await VisibleLeadIds(scope).AnyAsync(id => id == leadId, ct)) return Array.Empty<LeadDocument>();
        return await _db.LeadDocuments.AsNoTracking().Where(d => d.LeadId == leadId).OrderByDescending(d => d.CreatedAt).ToListAsync(ct);
    }

    public async Task<LeadResult> UploadAsync(int leadId, string? title, Stream content, string originalFileName, long length, LeadScope scope, string actorUserId, CancellationToken ct = default)
    {
        if (!await VisibleLeadIds(scope).AnyAsync(id => id == leadId, ct)) return LeadResult.Fail("leads.err.notFound");
        var save = await _storage.SaveAsync(content, originalFileName, length, ct);
        if (!save.Success) return LeadResult.Fail(save.ErrorKey!);

        var display = SafeFileName(originalFileName);
        var docTitle = string.IsNullOrWhiteSpace(title) ? Path.GetFileNameWithoutExtension(display) : Clean(title, 200);
        if (string.IsNullOrWhiteSpace(docTitle)) docTitle = display;
        var doc = new LeadDocument
        {
            LeadId = leadId,
            Title = docTitle,
            FileName = display,
            StoragePath = save.StoredName!,
            ContentType = save.ContentType,
            SizeBytes = save.SizeBytes,
            UploadedByUserId = actorUserId
        };
        _db.LeadDocuments.Add(doc);
        await _activity.AddAsync(new LeadActivityRequest
        {
            LeadId = leadId, Type = LeadActivityType.DocumentAdded, Body = Cut(docTitle, 300), ActorUserId = actorUserId
        }, saveChanges: false, ct);
        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch
        {
            _storage.Delete(save.StoredName);
            throw;
        }
        await _audit.LogAsync("LeadDocumentAdded", nameof(Lead), leadId.ToString(), "Document added to lead", new { documentId = doc.Id });
        return LeadResult.Ok(leadId);
    }

    /// <summary>Opens the file for download after the scope check. Null when missing or outside the scope.</summary>
    public async Task<(LeadDocument Document, LeadDocumentFile File)?> OpenAsync(int documentId, LeadScope scope, CancellationToken ct = default)
    {
        var doc = await _db.LeadDocuments.AsNoTracking().FirstOrDefaultAsync(d => d.Id == documentId, ct);
        if (doc == null) return null;
        if (!await VisibleLeadIds(scope).AnyAsync(id => id == doc.LeadId, ct)) return null;
        var file = _storage.Open(doc.StoragePath);
        return file == null ? null : (doc, file);
    }

    public async Task<LeadResult> DeleteAsync(int documentId, LeadScope scope, string actorUserId, CancellationToken ct = default)
    {
        var doc = await _db.LeadDocuments.FirstOrDefaultAsync(d => d.Id == documentId, ct);
        if (doc == null || !await VisibleLeadIds(scope).AnyAsync(id => id == doc.LeadId, ct)) return LeadResult.Fail("leads.err.notFound");
        var leadId = doc.LeadId;
        doc.IsDeleted = true;
        await _db.SaveChangesAsync(ct);
        _storage.Delete(doc.StoragePath);
        await _audit.LogAsync("LeadDocumentDeleted", nameof(Lead), leadId.ToString(), "Document removed from lead", new { documentId });
        return LeadResult.Ok(leadId);
    }

    private static string SafeFileName(string? name)
    {
        var file = Path.GetFileName((name ?? string.Empty).Replace('\\', '/'));
        var sb = new StringBuilder();
        foreach (var ch in file) if (!char.IsControl(ch) && ch != '"' && ch != '<' && ch != '>' && ch != '|' && ch != ':' && ch != '*' && ch != '?') sb.Append(ch);
        var clean = sb.ToString().Trim();
        if (clean.Length == 0) clean = "document";
        return clean.Length > 200 ? clean[^200..] : clean;
    }

    private static string Clean(string value, int max)
    {
        var sb = new StringBuilder();
        foreach (var ch in value.Trim()) if (!char.IsControl(ch)) sb.Append(ch);
        var text = sb.ToString().Trim();
        return text.Length > max ? text[..max] : text;
    }

    private static string Cut(string value, int max) => value.Length > max ? value[..max] : value;
}
