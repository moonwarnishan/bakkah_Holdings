using Microsoft.AspNetCore.Http;

namespace BakkahHolding.Application.Interfaces;

public interface IImageService
{
    Task<ImageUploadResult> UploadImageAsync(IFormFile file, string folder, ImageOptions? options = null);
    Task<ImageUploadResult> UploadAndConvertToWebPAsync(IFormFile file, string folder, ImageOptions? options = null);
    Task<bool> DeleteImageAsync(string imagePath);
    string GetOptimizedImageUrl(string? imagePath, int? width = null, int? height = null);

    /// <summary>
    /// Creates "thumb_{name}" next to an existing wwwroot image if it is missing (used to backfill
    /// card thumbnails for images uploaded before thumbnails were generated). True when it exists.
    /// </summary>
    bool EnsureThumbnail(string imagePath, int width = 640, int height = 640);
}

public class ImageUploadResult
{
    public bool Success { get; set; }
    public string? ImagePath { get; set; }
    public string? WebPPath { get; set; }
    public string? ErrorMessage { get; set; }
    public long OriginalSize { get; set; }
    public long OptimizedSize { get; set; }
}

public class ImageOptions
{
    public int MaxWidth { get; set; } = 1920;
    public int MaxHeight { get; set; } = int.MaxValue;
    public int Quality { get; set; } = 85;
    public bool GenerateThumbnail { get; set; } = false;
    public int ThumbnailWidth { get; set; } = 400;
    public int ThumbnailHeight { get; set; } = 300;
    public bool KeepOriginal { get; set; } = false;
}
