using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using BakkahHolding.Application.Interfaces;
using SkiaSharp;

namespace BakkahHolding.Application.Services;

public class ImageService : IImageService
{
    private readonly IWebHostEnvironment _environment;
    private readonly ILogger<ImageService> _logger;
    private readonly string[] _allowedExtensions = { ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".webp" };
    private const long MaxFileSizeBytes = 15 * 1024 * 1024; // 15 MB per image

    // The 15 MB limit above is on the COMPRESSED upload. A tiny PNG/WebP can still describe a
    // 20,000 x 20,000 image that decodes to ~1.6 GB of native memory and takes the worker process
    // down. Read the header first and refuse anything above this many pixels / this edge length.
    private const int MaxImageEdgePixels = 8000;
    private const long MaxImageTotalPixels = 40_000_000L; // 40 MP

    public ImageService(IWebHostEnvironment environment, ILogger<ImageService> logger)
    {
        _environment = environment;
        _logger = logger;
    }

    public async Task<ImageUploadResult> UploadImageAsync(IFormFile file, string folder, ImageOptions? options = null)
    {
        return await UploadAndConvertToWebPAsync(file, folder, options);
    }

    public async Task<ImageUploadResult> UploadAndConvertToWebPAsync(IFormFile file, string folder, ImageOptions? options = null)
    {
        options ??= new ImageOptions();

        var result = new ImageUploadResult { OriginalSize = file.Length };

        try
        {
            // Validate file
            var validation = ValidateFile(file);
            if (!validation.isValid)
            {
                result.ErrorMessage = validation.error;
                return result;
            }

            // Create directory
            var uploadPath = Path.Combine(_environment.WebRootPath, "images", folder);
            if (!Directory.Exists(uploadPath))
            {
                Directory.CreateDirectory(uploadPath);
            }

            // Generate unique filename
            var fileName = $"{Guid.NewGuid()}.webp";
            var filePath = Path.Combine(uploadPath, fileName);

            // Buffer the upload into memory so the CPU-bound decode/resize/encode work
            // below can run on a background thread instead of blocking the request thread.
            using var inputStream = new MemoryStream();
            await file.CopyToAsync(inputStream);
            inputStream.Position = 0;

            var processResult = await Task.Run(() => ProcessAndSaveImage(inputStream, filePath, uploadPath, fileName, options));

            if (!processResult.success)
            {
                result.ErrorMessage = processResult.error;
                return result;
            }

            result.Success = true;
            result.ImagePath = $"/images/{folder}/{fileName}";
            result.WebPPath = result.ImagePath;
            result.OptimizedSize = new FileInfo(filePath).Length;
        }
        catch (Exception ex)
        {
            result.ErrorMessage = $"Error processing image: {ex.Message}";
        }

        return result;
    }

    private (bool success, string? error) ProcessAndSaveImage(Stream inputStream, string filePath, string uploadPath, string fileName, ImageOptions options)
    {
        // Inspect dimensions from the header before allocating the full bitmap.
        using var codec = SKCodec.Create(inputStream);
        if (codec == null)
        {
            return (false, "Could not process image file.");
        }

        var info = codec.Info;
        if (info.Width <= 0 || info.Height <= 0)
        {
            return (false, "Could not read the image dimensions.");
        }

        if (info.Width > MaxImageEdgePixels || info.Height > MaxImageEdgePixels
            || (long)info.Width * info.Height > MaxImageTotalPixels)
        {
            _logger.LogWarning("Rejected oversized image {Width}x{Height} ({FileName})", info.Width, info.Height, fileName);
            return (false, $"Image dimensions are too large ({info.Width}x{info.Height}). Maximum is {MaxImageEdgePixels}x{MaxImageEdgePixels} pixels.");
        }

        using var decodedBitmap = SKBitmap.Decode(codec);
        if (decodedBitmap == null)
        {
            return (false, "Could not process image file.");
        }

        // Phone cameras store the sensor image as-is and record the real orientation in EXIF.
        // Browsers honour that tag (so the preview looked right), but decoding ignores it and the
        // WebP we write carries no EXIF - so portrait photos ended up turned on their side.
        // Bake the orientation into the pixels before resizing/encoding.
        var orientedBitmap = ApplyExifOrientation(decodedBitmap, codec.EncodedOrigin);
        using var ownedOriented = orientedBitmap != decodedBitmap ? orientedBitmap : null;
        var originalBitmap = orientedBitmap;

        var resizedBitmap = ResizeImage(originalBitmap, options.MaxWidth, options.MaxHeight);
        try
        {
            using var image = SKImage.FromBitmap(resizedBitmap);
            using var data = image.Encode(SKEncodedImageFormat.Webp, options.Quality);

            using (var outputStream = File.Create(filePath))
            {
                data.SaveTo(outputStream);
            }

            if (options.GenerateThumbnail)
            {
                GenerateThumbnail(resizedBitmap, uploadPath, fileName, options);
            }

            return (true, null);
        }
        finally
        {
            if (resizedBitmap != originalBitmap)
            {
                resizedBitmap.Dispose();
            }
        }
    }

    /// <summary>Returns a new bitmap rotated/flipped so it displays upright (or the same bitmap if already upright).</summary>
    private static SKBitmap ApplyExifOrientation(SKBitmap source, SKEncodedOrigin origin)
    {
        if (origin == SKEncodedOrigin.TopLeft || origin == SKEncodedOrigin.Default) return source;

        var swap = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop
                          or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        var width = swap ? source.Height : source.Width;
        var height = swap ? source.Width : source.Height;

        var result = new SKBitmap(new SKImageInfo(width, height, source.ColorType, source.AlphaType, source.ColorSpace));
        using var canvas = new SKCanvas(result);
        switch (origin)
        {
            case SKEncodedOrigin.TopRight:      // mirrored horizontally
                canvas.Translate(width, 0); canvas.Scale(-1, 1); break;
            case SKEncodedOrigin.BottomRight:   // rotated 180
                canvas.Translate(width, height); canvas.RotateDegrees(180); break;
            case SKEncodedOrigin.BottomLeft:    // mirrored vertically
                canvas.Translate(0, height); canvas.Scale(1, -1); break;
            case SKEncodedOrigin.LeftTop:       // mirrored + rotated 90 (transpose)
                canvas.Scale(-1, 1); canvas.RotateDegrees(90); break;
            case SKEncodedOrigin.RightTop:      // rotated 90 clockwise (typical portrait phone photo)
                canvas.Translate(width, 0); canvas.RotateDegrees(90); break;
            case SKEncodedOrigin.RightBottom:   // mirrored + rotated 270 (transverse)
                // stored (sx, sy) lands at (width - sy, height - sx)
                canvas.SetMatrix(new SKMatrix(0, -1, width, -1, 0, height, 0, 0, 1)); break;
            case SKEncodedOrigin.LeftBottom:    // rotated 90 counter-clockwise
                canvas.Translate(0, height); canvas.RotateDegrees(270); break;
        }
        canvas.DrawBitmap(source, 0, 0);
        canvas.Flush();
        return result;
    }

    public async Task<bool> DeleteImageAsync(string imagePath)
    {
        try
        {
            if (string.IsNullOrEmpty(imagePath)) return false;

            var fullPath = Path.Combine(_environment.WebRootPath, imagePath.TrimStart('/'));

            if (File.Exists(fullPath))
            {
                await Task.Run(() => File.Delete(fullPath));

                // Also delete thumbnail if exists
                var thumbPath = GetThumbnailPath(fullPath);
                if (File.Exists(thumbPath))
                {
                    File.Delete(thumbPath);
                }

                return true;
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to delete image file at path: {ImagePath}", imagePath);
        }

        return false;
    }

    public string GetOptimizedImageUrl(string? imagePath, int? width = null, int? height = null)
    {
        if (string.IsNullOrEmpty(imagePath)) return "/images/placeholder.png";

        // If path already ends with .webp, return as is
        if (imagePath.EndsWith(".webp", StringComparison.OrdinalIgnoreCase))
        {
            return imagePath;
        }

        // Try to find .webp version
        var webpPath = Path.ChangeExtension(imagePath, ".webp");
        var fullWebpPath = Path.Combine(_environment.WebRootPath, webpPath.TrimStart('/'));

        if (File.Exists(fullWebpPath))
        {
            return webpPath;
        }

        return imagePath;
    }

    private (bool isValid, string? error) ValidateFile(IFormFile file)
    {
        if (file == null || file.Length == 0)
        {
            return (false, "No file provided.");
        }

        var extension = Path.GetExtension(file.FileName).ToLowerInvariant();
        if (!_allowedExtensions.Contains(extension))
        {
            return (false, $"File type {extension} is not allowed. Allowed types: {string.Join(", ", _allowedExtensions)}");
        }

        if (file.Length > MaxFileSizeBytes)
        {
            return (false, $"File is too large. Maximum allowed size is {MaxFileSizeBytes / (1024 * 1024)} MB.");
        }

        return (true, null);
    }

    private static SKBitmap ResizeImage(SKBitmap original, int maxWidth, int maxHeight)
    {
        var ratioX = (double)maxWidth / original.Width;
        var ratioY = (double)maxHeight / original.Height;
        var ratio = Math.Min(ratioX, ratioY);

        // Don't upscale
        if (ratio >= 1) return original;

        var newWidth = (int)(original.Width * ratio);
        var newHeight = (int)(original.Height * ratio);

        var resized = new SKBitmap(newWidth, newHeight, original.ColorType, original.AlphaType);

        using var canvas = new SKCanvas(resized);
        using var paint = new SKPaint
        {
            FilterQuality = SKFilterQuality.High,
            IsAntialias = true
        };

        canvas.DrawBitmap(original, new SKRect(0, 0, newWidth, newHeight), paint);

        return resized;
    }

    private void GenerateThumbnail(SKBitmap source, string uploadPath, string fileName, ImageOptions options)
    {
        SKBitmap? thumbBitmap = null;
        try
        {
            thumbBitmap = ResizeImage(source, options.ThumbnailWidth, options.ThumbnailHeight);
            var thumbFileName = $"thumb_{fileName}";
            var thumbPath = Path.Combine(uploadPath, thumbFileName);

            using var image = SKImage.FromBitmap(thumbBitmap);
            using var data = image.Encode(SKEncodedImageFormat.Webp, options.Quality);

            // Write to a temp file and rename, so a crash/recycle mid-write never leaves a truncated
            // thumbnail that cards would then serve.
            var tempPath = thumbPath + ".tmp";
            using (var outputStream = File.Create(tempPath))
            {
                data.SaveTo(outputStream);
            }
            File.Move(tempPath, thumbPath, overwrite: true);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to generate thumbnail for: {FileName}", fileName);
        }
        finally
        {
            // Native SkiaSharp memory is not reclaimed by the GC in time; always release it.
            if (thumbBitmap != null && thumbBitmap != source)
            {
                thumbBitmap.Dispose();
            }
        }
    }

    public bool EnsureThumbnail(string imagePath, int width = CardThumbnailWidth, int height = CardThumbnailHeight)
    {
        if (string.IsNullOrEmpty(imagePath)) return false;
        try
        {
            var fullPath = Path.Combine(_environment.WebRootPath,
                imagePath.TrimStart('/').Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(GetThumbnailPath(fullPath))) return true;
            if (!File.Exists(fullPath)) return false;

            using var codec = SKCodec.Create(fullPath);
            if (codec == null) return false;
            var info = codec.Info;
            if (info.Width > MaxImageEdgePixels || info.Height > MaxImageEdgePixels
                || (long)info.Width * info.Height > MaxImageTotalPixels) return false;

            using var bitmap = SKBitmap.Decode(codec);
            if (bitmap == null) return false;

            GenerateThumbnail(bitmap, Path.GetDirectoryName(fullPath)!, Path.GetFileName(fullPath),
                new ImageOptions { ThumbnailWidth = width, ThumbnailHeight = height, Quality = 80 });
            return File.Exists(GetThumbnailPath(fullPath));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to create thumbnail for {ImagePath}", imagePath);
            return false;
        }
    }

    /// <summary>Card thumbnails: sharp on 2x screens for cards up to ~320px wide.</summary>
    public const int CardThumbnailWidth = 640;
    public const int CardThumbnailHeight = 640;

    private static string GetThumbnailPath(string originalPath)
    {
        var directory = Path.GetDirectoryName(originalPath) ?? string.Empty;
        var fileName = Path.GetFileName(originalPath);
        return Path.Combine(directory, $"thumb_{fileName}");
    }
}
