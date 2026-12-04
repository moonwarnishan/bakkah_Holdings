using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace BakkahHolding.Infrastructure.Services.Leads.Pipeline;

public sealed record LeadDocumentSaveResult(bool Success, string? StoredName, string? ContentType, long SizeBytes, string? ErrorKey);

public sealed record LeadDocumentFile(Stream Stream, string ContentType);

/// <summary>
/// LM2: private storage for lead documents. The root is OUTSIDE wwwroot (App_Data/lead-documents, passed in by the web layer),
/// stored names are server generated hex + an allow-listed extension, the type is decided by the file's magic bytes
/// (never the client's content type), size is capped, and files are only ever served through a scope-checked controller action.
/// Other modules (privacy anonymization) delete files through <see cref="Delete"/> using LeadDocument.StoragePath.
/// </summary>
public sealed class LeadDocumentStorage
{
    public const long MaxBytes = 10 * 1024 * 1024;

    /// <summary>Stored names are exactly 32 hex chars plus an allow-listed extension.</summary>
    public static readonly Regex StoredNamePattern = new(@"^[0-9a-f]{32}\.(pdf|jpg|png|docx|xlsx|pptx|doc|xls|ppt)$", RegexOptions.Compiled);

    private readonly string _root;

    public LeadDocumentStorage(string rootPath) => _root = rootPath;

    public async Task<LeadDocumentSaveResult> SaveAsync(Stream input, string originalFileName, long length, CancellationToken ct = default)
    {
        if (input == null || length <= 0) return Fail("leads.pipeline.err.fileRequired");
        if (length > MaxBytes) return Fail("leads.pipeline.err.fileTooLarge");

        var header = new byte[8];
        var read = 0;
        while (read < header.Length)
        {
            var n = await input.ReadAsync(header.AsMemory(read, header.Length - read), ct);
            if (n == 0) break;
            read += n;
        }

        var declared = Path.GetExtension(originalFileName ?? string.Empty).ToLowerInvariant();
        string? ext = null;
        if (read >= 3 && header[0] == 0xFF && header[1] == 0xD8 && header[2] == 0xFF) ext = ".jpg";
        else if (read >= 8 && header[0] == 0x89 && header[1] == 0x50 && header[2] == 0x4E && header[3] == 0x47
                 && header[4] == 0x0D && header[5] == 0x0A && header[6] == 0x1A && header[7] == 0x0A) ext = ".png";
        else if (read >= 5 && header[0] == 0x25 && header[1] == 0x50 && header[2] == 0x44 && header[3] == 0x46 && header[4] == 0x2D) ext = ".pdf";
        else if (read >= 4 && header[0] == 0x50 && header[1] == 0x4B && header[2] == 0x03 && header[3] == 0x04
                 && declared is ".docx" or ".xlsx" or ".pptx") ext = declared;
        else if (read >= 8 && header[0] == 0xD0 && header[1] == 0xCF && header[2] == 0x11 && header[3] == 0xE0
                 && declared is ".doc" or ".xls" or ".ppt") ext = declared;
        if (ext == null) return Fail("leads.pipeline.err.fileType");

        Directory.CreateDirectory(_root);
        var name = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant() + ext;
        var path = Path.Combine(_root, name);

        // Re-write the already consumed header, then copy the rest with a hard cap (the declared length is client data).
        long written = 0;
        try
        {
            await using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            await output.WriteAsync(header.AsMemory(0, read), ct);
            written = read;
            var buffer = new byte[81920];
            int n;
            while ((n = await input.ReadAsync(buffer, ct)) > 0)
            {
                written += n;
                if (written > MaxBytes)
                {
                    output.Close();
                    TryDelete(path);
                    return Fail("leads.pipeline.err.fileTooLarge");
                }
                await output.WriteAsync(buffer.AsMemory(0, n), ct);
            }
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            TryDelete(path);
            return Fail("leads.pipeline.err.fileFailed");
        }
        return new LeadDocumentSaveResult(true, name, ContentTypeFor(ext), written, null);
    }

    /// <summary>Opens a stored file. Null for anything that is not a server-generated name or does not exist.</summary>
    public LeadDocumentFile? Open(string? storedName)
    {
        if (string.IsNullOrEmpty(storedName) || !StoredNamePattern.IsMatch(storedName)) return null;
        var path = Path.Combine(_root, storedName);
        if (!File.Exists(path)) return null;
        return new LeadDocumentFile(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read), ContentTypeFor(Path.GetExtension(storedName)));
    }

    /// <summary>Best-effort removal of a stored file (ignored for non-generated names).</summary>
    public void Delete(string? storedName)
    {
        if (string.IsNullOrEmpty(storedName) || !StoredNamePattern.IsMatch(storedName)) return;
        TryDelete(Path.Combine(_root, storedName));
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static LeadDocumentSaveResult Fail(string key) => new(false, null, null, 0, key);

    private static string ContentTypeFor(string ext) => ext.ToLowerInvariant() switch
    {
        ".jpg" => "image/jpeg",
        ".png" => "image/png",
        ".pdf" => "application/pdf",
        ".docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        ".xlsx" => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
        ".pptx" => "application/vnd.openxmlformats-officedocument.presentationml.presentation",
        ".doc" => "application/msword",
        ".xls" => "application/vnd.ms-excel",
        ".ppt" => "application/vnd.ms-powerpoint",
        _ => "application/octet-stream"
    };
}
