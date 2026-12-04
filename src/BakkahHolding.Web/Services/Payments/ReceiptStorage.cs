using System.Security.Cryptography;
using BakkahHolding.Infrastructure.Services.Payments;

namespace BakkahHolding.Web.Services.Payments;

public sealed record ReceiptSaveResult(bool Success, string? StoredName, string? ErrorKey);

public sealed record ReceiptFile(Stream Stream, string ContentType, string DownloadName);

/// <summary>
/// Stores bank-transfer proof files OUTSIDE wwwroot (App_Data/payment-receipts) so they are never publicly
/// reachable; they are served only through permission-checked actions. The type is decided by the file's
/// magic bytes (not the client's name or content type), the stored name is server generated, size is capped.
/// </summary>
public sealed class ReceiptStorage
{
    public const long MaxBytes = 5 * 1024 * 1024;

    private readonly string _root;

    public ReceiptStorage(IWebHostEnvironment env)
    {
        _root = Path.Combine(env.ContentRootPath, "App_Data", "payment-receipts");
    }

    public async Task<ReceiptSaveResult> SaveAsync(IFormFile? file, CancellationToken ct = default)
    {
        if (file == null || file.Length == 0) return new ReceiptSaveResult(false, null, "payments.error.receiptRequired");
        if (file.Length > MaxBytes) return new ReceiptSaveResult(false, null, "payments.error.receiptTooLarge");

        await using var input = file.OpenReadStream();
        var header = new byte[8];
        var read = await input.ReadAsync(header.AsMemory(0, header.Length), ct);

        string? ext = null;
        if (read >= 3 && header[0] == 0xFF && header[1] == 0xD8 && header[2] == 0xFF) ext = ".jpg";
        else if (read >= 8 && header[0] == 0x89 && header[1] == 0x50 && header[2] == 0x4E && header[3] == 0x47
                 && header[4] == 0x0D && header[5] == 0x0A && header[6] == 0x1A && header[7] == 0x0A) ext = ".png";
        else if (read >= 5 && header[0] == 0x25 && header[1] == 0x50 && header[2] == 0x44 && header[3] == 0x46 && header[4] == 0x2D) ext = ".pdf";
        if (ext == null) return new ReceiptSaveResult(false, null, "payments.error.receiptType");

        Directory.CreateDirectory(_root);
        var name = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant() + ext;
        var path = Path.Combine(_root, name);

        input.Seek(0, SeekOrigin.Begin);
        await using (var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            await input.CopyToAsync(output, ct);
        }
        return new ReceiptSaveResult(true, name, null);
    }

    /// <summary>Removes a stored receipt (used when a submission fails validation after the upload).</summary>
    public void Delete(string? storedName)
    {
        if (string.IsNullOrEmpty(storedName) || !BankTransferService.ReceiptNamePattern.IsMatch(storedName)) return;
        try { File.Delete(Path.Combine(_root, storedName)); } catch (IOException) { /* best effort */ }
    }

    /// <summary>Opens a stored receipt. Returns null for anything that is not a server-generated name.</summary>
    public ReceiptFile? Open(string? storedName)
    {
        if (string.IsNullOrEmpty(storedName) || !BankTransferService.ReceiptNamePattern.IsMatch(storedName)) return null;
        var path = Path.Combine(_root, storedName);
        if (!File.Exists(path)) return null;
        var contentType = Path.GetExtension(storedName) switch
        {
            ".jpg" => "image/jpeg",
            ".png" => "image/png",
            _ => "application/pdf"
        };
        return new ReceiptFile(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read), contentType, "receipt" + Path.GetExtension(storedName));
    }
}
