using System.Text;

namespace BakkahHolding.Web.Services.SettingsCms;

public sealed record BrandAssetResult(bool Success, string? Path, string? ErrorKey);

/// <summary>
/// Stores admin-uploaded brand images (logos, favicon, Open Graph image, email logo) under
/// wwwroot/images/brand/uploads. Accepts PNG, JPEG, WebP, ICO and SVG only. The file signature is checked (the extension
/// alone is never trusted), SVG files containing scripts, event handlers or external references are rejected, and the
/// stored name is a new GUID so a client controlled name never reaches the disk.
/// </summary>
public interface IBrandAssetStorage
{
    Task<BrandAssetResult> SaveAsync(IFormFile file, CancellationToken ct = default);
}

public sealed class BrandAssetStorage : IBrandAssetStorage
{
    public const long MaxBytes = 2 * 1024 * 1024;
    public const string PublicFolder = "/images/brand/uploads/";

    private readonly IWebHostEnvironment _env;

    public BrandAssetStorage(IWebHostEnvironment env) => _env = env;

    public async Task<BrandAssetResult> SaveAsync(IFormFile file, CancellationToken ct = default)
    {
        if (file == null || file.Length == 0) return new BrandAssetResult(false, null, "settings.err.uploadEmpty");
        if (file.Length > MaxBytes) return new BrandAssetResult(false, null, "settings.err.uploadTooLarge");

        var extension = System.IO.Path.GetExtension(file.FileName).ToLowerInvariant();
        if (extension is not (".png" or ".jpg" or ".jpeg" or ".webp" or ".ico" or ".svg"))
            return new BrandAssetResult(false, null, "settings.err.uploadType");

        byte[] bytes;
        await using (var input = file.OpenReadStream())
        using (var ms = new MemoryStream())
        {
            await input.CopyToAsync(ms, ct);
            bytes = ms.ToArray();
        }

        if (!SignatureMatches(extension, bytes)) return new BrandAssetResult(false, null, "settings.err.uploadContent");

        var folder = System.IO.Path.Combine(_env.WebRootPath, "images", "brand", "uploads");
        Directory.CreateDirectory(folder);
        var name = Guid.NewGuid().ToString("N") + (extension == ".jpeg" ? ".jpg" : extension);
        await File.WriteAllBytesAsync(System.IO.Path.Combine(folder, name), bytes, ct);
        return new BrandAssetResult(true, PublicFolder + name, null);
    }

    /// <summary>File signature check per extension; public so it can be unit tested.</summary>
    public static bool SignatureMatches(string extension, byte[] b)
    {
        switch (extension)
        {
            case ".png":
                return b.Length > 8 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47;
            case ".jpg":
            case ".jpeg":
                return b.Length > 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF;
            case ".webp":
                return b.Length > 12 && b[0] == (byte)'R' && b[1] == (byte)'I' && b[2] == (byte)'F' && b[3] == (byte)'F'
                       && b[8] == (byte)'W' && b[9] == (byte)'E' && b[10] == (byte)'B' && b[11] == (byte)'P';
            case ".ico":
                return b.Length > 4 && b[0] == 0 && b[1] == 0 && b[2] == 1 && b[3] == 0;
            case ".svg":
                return SvgSanitizer.IsSafe(b);
            default:
                return false;
        }
    }
}
