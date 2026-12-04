using BakkahHolding.Application.Common;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Entities;

namespace BakkahHolding.Application.Services;

public class AgentApplicationService : IAgentApplicationService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly IWebHostEnvironment _environment;
    private readonly IImageService _imageService;
    private readonly ILogger<AgentApplicationService> _logger;

    public AgentApplicationService(
        IUnitOfWork unitOfWork,
        IWebHostEnvironment environment,
        IImageService imageService,
        ILogger<AgentApplicationService> logger)
    {
        _unitOfWork = unitOfWork;
        _environment = environment;
        _imageService = imageService;
        _logger = logger;
    }

    public async Task<AgentApplication?> GetLatestApplicationForUserAsync(string userId)
    {
        return await _unitOfWork.AgentApplications.Query()
            .Where(a => a.UserId == userId)
            .OrderByDescending(a => a.CreatedAt)
            .FirstOrDefaultAsync();
    }

    public async Task<AgentApplicationSubmitResult> SubmitApplicationAsync(string userId, AgentApplicationSubmission submission)
    {
        _logger.LogInformation("Processing agent application for user {UserId} ({Email})", userId, submission.Email);

        if (string.IsNullOrWhiteSpace(submission.FullName))
        {
            _logger.LogWarning("Agent application validation failed: FullName is required");
            return Fail("Full name is required.");
        }

        if (string.IsNullOrWhiteSpace(submission.Email))
        {
            _logger.LogWarning("Agent application validation failed: Email is required");
            return Fail("Email is required.");
        }

        if (string.IsNullOrWhiteSpace(submission.PhoneNumber))
        {
            _logger.LogWarning("Agent application validation failed: PhoneNumber is required");
            return Fail("Phone number is required.");
        }

        if (string.IsNullOrWhiteSpace(submission.Address))
        {
            _logger.LogWarning("Agent application validation failed: Address is required");
            return Fail("Address is required.");
        }

        if (string.IsNullOrWhiteSpace(submission.City))
        {
            _logger.LogWarning("Agent application validation failed: City is required");
            return Fail("City is required.");
        }

        if (submission.NationalIdDocument == null)
        {
            _logger.LogWarning("Agent application validation failed: National ID document is required");
            return Fail("National ID document is required.");
        }

        if (submission.ProofOfAddressDocument == null)
        {
            _logger.LogWarning("Agent application validation failed: Proof of address document is required");
            return Fail("Proof of address document is required.");
        }

        if (submission.ProfilePhoto == null)
        {
            _logger.LogWarning("Agent application validation failed: Profile photo is required");
            return Fail("Profile photo is required.");
        }

        var existingApplication = await _unitOfWork.AgentApplications.Query()
            .Where(a => a.UserId == userId && (a.Status == AgentApplicationStatus.Pending || a.Status == AgentApplicationStatus.UnderReview))
            .FirstOrDefaultAsync();

        if (existingApplication != null)
        {
            _logger.LogWarning("User {UserId} already has a pending application (ID: {ApplicationId})", userId, existingApplication.Id);
            return Fail("You already have a pending application.");
        }

        var rejectedApplication = await _unitOfWork.AgentApplications.Query()
            .Where(a => a.UserId == userId && a.Status == AgentApplicationStatus.Rejected)
            .OrderByDescending(a => a.CreatedAt)
            .FirstOrDefaultAsync();

        try
        {
            var application = new AgentApplication
            {
                UserId = userId,
                FullName = submission.FullName.Trim(),
                Email = submission.Email.Trim(),
                PhoneNumber = submission.PhoneNumber.Trim(),
                Address = submission.Address.Trim(),
                City = submission.City.Trim(),
                State = submission.State?.Trim(),
                ZipCode = submission.ZipCode?.Trim(),
                LicenseNumber = submission.LicenseNumber?.Trim(),
                YearsOfExperience = submission.YearsOfExperience,
                Specialization = submission.Specialization?.Trim(),
                Bio = submission.Bio?.Trim(),
                Status = AgentApplicationStatus.Pending,
                SubmissionCount = rejectedApplication != null ? rejectedApplication.SubmissionCount + 1 : 1
            };

            var uploadsFolder = Path.Combine(_environment.WebRootPath, "uploads", "agent-applications", userId);
            if (!Directory.Exists(uploadsFolder))
            {
                Directory.CreateDirectory(uploadsFolder);
                _logger.LogInformation("Created uploads folder: {Folder}", uploadsFolder);
            }

            if (submission.NationalIdDocument != null)
            {
                application.NationalIdDocument = await SaveFileAsync(submission.NationalIdDocument, uploadsFolder, "national-id");
                _logger.LogInformation("Saved national ID document: {Path}", application.NationalIdDocument);
            }

            if (submission.LicenseDocument != null)
            {
                application.LicenseDocument = await SaveFileAsync(submission.LicenseDocument, uploadsFolder, "license");
                _logger.LogInformation("Saved license document: {Path}", application.LicenseDocument);
            }

            if (submission.ProofOfAddressDocument != null)
            {
                application.ProofOfAddressDocument = await SaveFileAsync(submission.ProofOfAddressDocument, uploadsFolder, "proof-of-address");
                _logger.LogInformation("Saved proof of address document: {Path}", application.ProofOfAddressDocument);
            }

            if (submission.ProfilePhoto != null)
            {
                var photoResult = await _imageService.UploadAndConvertToWebPAsync(submission.ProfilePhoto, "agent-applications", new ImageOptions { MaxWidth = 600, MaxHeight = 600, Quality = 85 });
                application.ProfilePhoto = photoResult.Success ? photoResult.ImagePath! : string.Empty;
                _logger.LogInformation("Saved profile photo: {Path}", application.ProfilePhoto);
            }

            if (submission.AdditionalDocument != null)
            {
                application.AdditionalDocument = await SaveFileAsync(submission.AdditionalDocument, uploadsFolder, "additional");
                _logger.LogInformation("Saved additional document: {Path}", application.AdditionalDocument);
            }

            await _unitOfWork.AgentApplications.AddAsync(application);

            var notification = new UserNotification
            {
                UserId = userId,
                Title = NotificationText.Make("notif.agentApplication.submitted.title"),
                Message = NotificationText.Make("notif.agentApplication.submitted.message"),
                Type = NotificationType.Info,
                ActionUrl = "/User/AgentApplication"
            };
            await _unitOfWork.UserNotifications.AddAsync(notification);

            await _unitOfWork.SaveChangesAsync();

            _logger.LogInformation("Agent application {ApplicationId} submitted successfully for user {UserId}", application.Id, userId);

            return new AgentApplicationSubmitResult { Success = true, Application = application };
        }
        catch (InvalidDataException ex)
        {
            // Rejected document (type / size / content). Tell the applicant what to fix.
            return Fail(ex.Message);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error submitting agent application for user {UserId}", userId);
            return Fail("An error occurred while submitting your application. Please try again.");
        }
    }

    private static AgentApplicationSubmitResult Fail(string message) =>
        new() { Success = false, ErrorMessage = message };

    // Only document/image types an applicant could legitimately send. This used to accept ANY
    // extension and wrote it under the publicly served wwwroot/uploads folder - which is how an
    // .aspx web shell ended up on the site. Content is also sniffed by magic bytes, so renaming
    // shell.aspx to shell.pdf does not get through either.
    private static readonly HashSet<string> AllowedDocumentExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".pdf", ".jpg", ".jpeg", ".png", ".webp", ".doc", ".docx"
    };
    private const long MaxDocumentBytes = 10 * 1024 * 1024; // 10 MB per document

    private static async Task<string> SaveFileAsync(IFormFile file, string folder, string prefix)
    {
        var extension = Path.GetExtension(file.FileName);
        if (string.IsNullOrEmpty(extension) || !AllowedDocumentExtensions.Contains(extension))
        {
            throw new InvalidDataException("Only PDF, JPG, PNG, WEBP, DOC and DOCX documents are accepted.");
        }

        if (file.Length <= 0 || file.Length > MaxDocumentBytes)
        {
            throw new InvalidDataException("Each document must be between 1 byte and 10 MB.");
        }

        if (!await LooksLikeAllowedDocumentAsync(file, extension))
        {
            throw new InvalidDataException("The uploaded file does not match its extension and was rejected.");
        }

        var fileName = $"{prefix}_{Guid.NewGuid()}{extension.ToLowerInvariant()}";
        var filePath = Path.Combine(folder, fileName);

        using (var stream = new FileStream(filePath, FileMode.Create))
        {
            await file.CopyToAsync(stream);
        }

        return $"/uploads/agent-applications/{Path.GetFileName(folder)}/{fileName}";
    }

    /// <summary>True when the file content really is the type its extension claims (magic bytes). Also used for job-application CVs.</summary>
    public static async Task<bool> LooksLikeAllowedDocumentAsync(IFormFile file, string extension)
    {
        var header = new byte[12];
        int read;
        using (var stream = file.OpenReadStream())
        {
            read = await stream.ReadAsync(header.AsMemory(0, header.Length));
        }
        if (read < 4) return false;

        static bool StartsWith(byte[] buffer, params byte[] signature)
        {
            if (buffer.Length < signature.Length) return false;
            for (var i = 0; i < signature.Length; i++) if (buffer[i] != signature[i]) return false;
            return true;
        }

        return extension.ToLowerInvariant() switch
        {
            ".pdf" => StartsWith(header, 0x25, 0x50, 0x44, 0x46),                         // %PDF
            ".jpg" or ".jpeg" => StartsWith(header, 0xFF, 0xD8, 0xFF),
            ".png" => StartsWith(header, 0x89, 0x50, 0x4E, 0x47),
            ".webp" => StartsWith(header, 0x52, 0x49, 0x46, 0x46) && read >= 12
                       && header[8] == 0x57 && header[9] == 0x45 && header[10] == 0x42 && header[11] == 0x50, // RIFF....WEBP
            ".docx" => StartsWith(header, 0x50, 0x4B, 0x03, 0x04),                        // ZIP container
            ".doc" => StartsWith(header, 0xD0, 0xCF, 0x11, 0xE0),                         // OLE compound file
            _ => false
        };
    }
}
