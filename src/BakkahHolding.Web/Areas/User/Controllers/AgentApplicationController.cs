using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Infrastructure.Data;
using BakkahHolding.Web.Filters;
using BakkahHolding.Web.Security;

namespace BakkahHolding.Web.Areas.User.Controllers;

[Area(AppConstants.Areas.User)]
[HasPermission(Permissions.Customer.AgentApplication)]
public class AgentApplicationController : Controller
{
    private readonly IAgentApplicationService _agentApplicationService;
    private readonly UserManager<ApplicationUser> _userManager;

    public AgentApplicationController(
        IAgentApplicationService agentApplicationService,
        UserManager<ApplicationUser> userManager)
    {
        _agentApplicationService = agentApplicationService;
        _userManager = userManager;
    }

    [RequireEmailVerified]
    public async Task<IActionResult> Index()
    {
        var user = await _userManager.GetUserAsync(User);
        if (user == null) return RedirectToAction("Index", "Dashboard");

        // Check if user is already an agent
        var isAgent = await _userManager.IsInRoleAsync(user, AppConstants.Roles.Agent);
        if (isAgent)
        {
            TempData["Info"] = "flash.you.are.already.an.agent";
            return RedirectToAction("Index", "Dashboard");
        }

        // Get existing application if any
        var application = await _agentApplicationService.GetLatestApplicationForUserAsync(user.Id);

        var model = new AgentApplicationViewModel
        {
            User = user,
            ExistingApplication = application
        };

        return View(model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequireEmailVerified]
    public async Task<IActionResult> Apply(AgentApplicationFormModel model)
    {
        var user = await _userManager.GetUserAsync(User);
        if (user == null)
        {
            return RedirectToAction("Index", "Dashboard");
        }

        // Check if user is already an agent
        var isAgent = await _userManager.IsInRoleAsync(user, AppConstants.Roles.Agent);
        if (isAgent)
        {
            TempData["Error"] = "flash.you.are.already.an.agent";
            return RedirectToAction(nameof(Index));
        }

        var submission = new AgentApplicationSubmission
        {
            FullName = model.FullName,
            Email = model.Email,
            PhoneNumber = model.PhoneNumber,
            Address = model.Address,
            City = model.City,
            State = model.State,
            ZipCode = model.ZipCode,
            LicenseNumber = model.LicenseNumber,
            YearsOfExperience = model.YearsOfExperience,
            Specialization = model.Specialization,
            Bio = model.Bio,
            NationalIdDocument = model.NationalIdDocument,
            LicenseDocument = model.LicenseDocument,
            ProofOfAddressDocument = model.ProofOfAddressDocument,
            ProfilePhoto = model.ProfilePhoto,
            AdditionalDocument = model.AdditionalDocument
        };

        var result = await _agentApplicationService.SubmitApplicationAsync(user.Id, submission);

        if (!result.Success)
        {
            TempData["Error"] = result.ErrorMessage;
            return RedirectToAction(nameof(Index));
        }

        TempData["Success"] = "flash.your.agent.application.has.been.submitted.successfully.we.will.review.it.and.get.back.to.you.soon";
        return RedirectToAction(nameof(Index));
    }
}

public class AgentApplicationViewModel
{
    public ApplicationUser User { get; set; } = null!;
    public AgentApplication? ExistingApplication { get; set; }
}

public class AgentApplicationFormModel
{
    public string FullName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string PhoneNumber { get; set; } = string.Empty;
    public string Address { get; set; } = string.Empty;
    public string City { get; set; } = string.Empty;
    public string? State { get; set; }
    public string? ZipCode { get; set; }
    public string? LicenseNumber { get; set; }
    public int YearsOfExperience { get; set; }
    public string? Specialization { get; set; }
    public string? Bio { get; set; }

    public IFormFile? NationalIdDocument { get; set; }
    public IFormFile? LicenseDocument { get; set; }
    public IFormFile? ProofOfAddressDocument { get; set; }
    public IFormFile? ProfilePhoto { get; set; }
    public IFormFile? AdditionalDocument { get; set; }
}
