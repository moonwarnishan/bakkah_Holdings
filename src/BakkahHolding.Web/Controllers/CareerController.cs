using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Entities;

namespace BakkahHolding.Web.Controllers;

// Public by design: anonymous visitors use this part of the site (no data of other users is exposed).
[Microsoft.AspNetCore.Authorization.AllowAnonymous]
public class CareerController : Controller
{
    private readonly ICareerService _careerService;
    private readonly IWebHostEnvironment _environment;

    public CareerController(ICareerService careerService, IWebHostEnvironment environment)
    {
        _careerService = careerService;
        _environment = environment;
    }

    public async Task<IActionResult> Index()
    {
        var careers = await _careerService.GetActiveCareersAsync();
        return View(careers);
    }

    public async Task<IActionResult> Details(int id)
    {
        var career = await _careerService.GetCareerByIdAsync(id);
        if (career == null || !career.IsActive)
            return NotFound();

        return View(career);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(10 * 1024 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = 10 * 1024 * 1024)]
    [Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("contact-form")]
    public async Task<IActionResult> Apply(
        // explicit allow-list: Id, Status and AdminNotes must never be settable by the applicant
        [Bind("CareerId,FullName,Email,Phone,HighestDegree,Institution,ExperienceYears,NoticePeriod,CurrentEmployer,CurrentPosition,ExpectedSalary")] JobApplication application,
        IFormFile? cvFile)
    {
        var career = await _careerService.GetCareerByIdAsync(application.CareerId);
        if (career == null || !career.IsActive)
            return NotFound();

        // Honeypot: bots fill the hidden field. Pretend it worked.
        if (!string.IsNullOrWhiteSpace(Request.Form["AlternatePhone2"]))
        {
            TempData["ApplySuccess"] = "public.careers.applied";
            return RedirectToAction(nameof(Details), new { id = application.CareerId });
        }

        if (string.IsNullOrWhiteSpace(application.FullName) || string.IsNullOrWhiteSpace(application.Email) || string.IsNullOrWhiteSpace(application.Phone)
            || !new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(application.Email))
        {
            TempData["ApplyError"] = "public.careers.invalid";
            return RedirectToAction(nameof(Details), new { id = application.CareerId });
        }

        var alreadyApplied = await _careerService.HasAppliedAsync(application.CareerId, application.Email);
        if (alreadyApplied)
        {
            TempData["ApplyError"] = "public.careers.alreadyApplied";
            return RedirectToAction(nameof(Details), new { id = application.CareerId });
        }

        if (cvFile != null && cvFile.Length > 0)
        {
            var ext = Path.GetExtension(cvFile.FileName).ToLowerInvariant();
            if (cvFile.Length > 10 * 1024 * 1024 || ext is not (".pdf" or ".doc" or ".docx")
                || !await BakkahHolding.Application.Services.AgentApplicationService.LooksLikeAllowedDocumentAsync(cvFile, ext))
            {
                TempData["ApplyError"] = "public.careers.badFile";
                return RedirectToAction(nameof(Details), new { id = application.CareerId });
            }

            var uploadDir = Path.Combine(_environment.WebRootPath, "uploads", "cv");
            Directory.CreateDirectory(uploadDir);
            var fileName = $"{Guid.NewGuid()}{ext}";
            var filePath = Path.Combine(uploadDir, fileName);
            await using (var stream = new FileStream(filePath, FileMode.Create))
            {
                await cvFile.CopyToAsync(stream);
            }
            application.CvPath = $"/uploads/cv/{fileName}";
        }

        application.Id = 0;
        application.Status = "Pending";
        application.AdminNotes = null;
        await _careerService.SubmitApplicationAsync(application);

        TempData["ApplySuccess"] = "public.careers.applied";
        return RedirectToAction(nameof(Details), new { id = application.CareerId });
    }
}
