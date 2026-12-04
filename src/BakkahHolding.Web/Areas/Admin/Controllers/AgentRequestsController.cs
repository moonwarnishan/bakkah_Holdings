using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Infrastructure.Data;
using BakkahHolding.Web.Security;

namespace BakkahHolding.Web.Areas.Admin.Controllers;

[Area(AppConstants.Areas.Admin)]
[HasPermission(Permissions.Agents.Applications)]
public class AgentRequestsController : Controller
{
    private readonly IAgentRequestService _agentRequestService;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly ILogger<AgentRequestsController> _logger;

    public AgentRequestsController(
        IAgentRequestService agentRequestService,
        UserManager<ApplicationUser> userManager,
        ILogger<AgentRequestsController> logger)
    {
        _agentRequestService = agentRequestService;
        _userManager = userManager;
        _logger = logger;
    }

    public async Task<IActionResult> Index(AgentApplicationStatus? status, int page = 1)
    {
        const int pageSize = 10;

        var (applications, totalItems, pendingCount, underReviewCount, approvedCount, rejectedCount) =
            await _agentRequestService.GetPagedApplicationsAsync(status, page, pageSize);
        var totalPages = (int)Math.Ceiling(totalItems / (double)pageSize);

        // Get user info for each application
        var userIds = applications.Select(a => a.UserId).Distinct().ToList();
        var users = await _userManager.Users.Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id);

        var model = new AgentRequestsListViewModel
        {
            Applications = applications.Select(a => new AgentRequestItemViewModel
            {
                Application = a,
                User = users.GetValueOrDefault(a.UserId)
            }).ToList(),
            StatusFilter = status,
            CurrentPage = page,
            TotalPages = totalPages,
            TotalItems = totalItems,
            PendingCount = pendingCount,
            UnderReviewCount = underReviewCount,
            ApprovedCount = approvedCount,
            RejectedCount = rejectedCount
        };

        return View(model);
    }

    public async Task<IActionResult> Details(int id)
    {
        var application = await _agentRequestService.GetApplicationByIdAsync(id);
        if (application == null)
        {
            TempData["Error"] = "flash.application.not.found";
            return RedirectToAction(nameof(Index));
        }

        var user = await _userManager.FindByIdAsync(application.UserId);

        var model = new AgentRequestDetailsViewModel
        {
            Application = application,
            User = user
        };

        return View(model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> MarkUnderReview(int id)
    {
        var (success, message) = await _agentRequestService.MarkUnderReviewAsync(id);
        return Json(new { success, message });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Approve(int id, string? adminNotes)
    {
        _logger.LogInformation("Admin approving agent application {ApplicationId}", id);

        var application = await _agentRequestService.GetApplicationByIdAsync(id);
        if (application == null)
        {
            _logger.LogWarning("Agent application {ApplicationId} not found for approval", id);
            return Json(new { success = false, message = "Application not found." });
        }

        var currentUser = await _userManager.GetUserAsync(User);
        var applicantUser = await _userManager.FindByIdAsync(application.UserId);

        if (applicantUser == null)
        {
            _logger.LogWarning("Applicant user {UserId} not found for application {ApplicationId}", application.UserId, id);
            return Json(new { success = false, message = "User not found." });
        }

        try
        {
            // Add Agent role to user (if not already assigned)
            var isAlreadyAgent = await _userManager.IsInRoleAsync(applicantUser, AppConstants.Roles.Agent);
            if (!isAlreadyAgent)
            {
                // Escalation check: the reviewer must hold every permission the Agent role carries (SuperAdmin always may).
                var assignable = await HttpContext.RequestServices.GetRequiredService<BakkahHolding.Application.Interfaces.IRoleAdministrationService>()
                    .GetAssignableRoleNamesAsync(User);
                if (!assignable.Contains(AppConstants.Roles.Agent))
                {
                    return Json(new { success = false, message = HttpContext.RequestServices.GetRequiredService<ILocalizer>()["roles.err.escalation"] });
                }
                var roleResult = await _userManager.AddToRoleAsync(applicantUser, AppConstants.Roles.Agent);
                if (!roleResult.Succeeded)
                {
                    _logger.LogError("Failed to assign agent role to user {UserId}: {Errors}",
                        applicantUser.Id, string.Join(", ", roleResult.Errors.Select(e => e.Description)));
                    return Json(new { success = false, message = "Failed to assign agent role." });
                }
                _logger.LogInformation("Agent role assigned to user {UserId}", applicantUser.Id);

                // The new role must take effect now (permission sets are cached) and the grant is audited.
                HttpContext.RequestServices.GetRequiredService<IPermissionService>().InvalidateAll();
                await HttpContext.RequestServices.GetRequiredService<IAuditLogService>().LogAsync(
                    RoleAuditActions.UserRolesChanged, "User", applicantUser.Id,
                    "Agent role granted to " + applicantUser.Email + " by approving agent application #" + id + ".",
                    new { User = applicantUser.Email, Added = new[] { AppConstants.Roles.Agent }, ApplicationId = id });
            }
            else
            {
                _logger.LogInformation("User {UserId} already has Agent role", applicantUser.Id);
            }

            // Persist the application/Agent-profile/notification workflow
            var (success, message, agentId) = await _agentRequestService.ApproveAsync(id, currentUser?.Id, adminNotes);
            if (!success)
            {
                return Json(new { success = false, message });
            }

            // Link agent profile to user
            applicantUser.AgentProfileId = agentId;
            await _userManager.UpdateAsync(applicantUser);

            _logger.LogInformation("Agent application {ApplicationId} approved by admin {AdminId}. User {UserId} is now an agent.",
                id, currentUser?.Id, applicantUser.Id);

            return Json(new { success = true, message });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error approving agent application {ApplicationId}", id);
            return Json(new { success = false, message = "An error occurred while approving the application." });
        }
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Reject(int id, string rejectionReason, string? adminNotes)
    {
        _logger.LogInformation("Admin rejecting agent application {ApplicationId}", id);

        var currentUser = await _userManager.GetUserAsync(User);
        var (success, message) = await _agentRequestService.RejectAsync(id, currentUser?.Id, rejectionReason, adminNotes);

        return Json(new { success, message });
    }

    [HttpGet]
    public async Task<IActionResult> GetApplicationDetails(int id)
    {
        var application = await _agentRequestService.GetApplicationByIdAsync(id);
        if (application == null)
        {
            return Json(new { success = false, message = "Application not found." });
        }

        var user = await _userManager.FindByIdAsync(application.UserId);

        return Json(new
        {
            success = true,
            application = new
            {
                application.Id,
                application.FullName,
                application.Email,
                application.PhoneNumber,
                application.Address,
                application.City,
                application.State,
                application.ZipCode,
                application.LicenseNumber,
                application.YearsOfExperience,
                application.Specialization,
                application.Bio,
                application.NationalIdDocument,
                application.LicenseDocument,
                application.ProofOfAddressDocument,
                application.ProfilePhoto,
                application.AdditionalDocument,
                Status = application.Status.ToString(),
                application.AdminNotes,
                application.RejectionReason,
                application.SubmissionCount,
                CreatedAt = application.CreatedAt.ToString("MMM dd, yyyy HH:mm"),
                ReviewedAt = application.ReviewedAt?.ToString("MMM dd, yyyy HH:mm")
            },
            user = user != null ? new
            {
                user.Id,
                user.Email,
                user.FirstName,
                user.LastName,
                user.PhoneNumber,
                user.ProfilePhoto,
                CreatedAt = user.CreatedAt?.ToString("MMM dd, yyyy")
            } : null
        });
    }
}

public class AgentRequestsListViewModel
{
    public List<AgentRequestItemViewModel> Applications { get; set; } = new();
    public AgentApplicationStatus? StatusFilter { get; set; }
    public int CurrentPage { get; set; }
    public int TotalPages { get; set; }
    public int TotalItems { get; set; }
    public int PendingCount { get; set; }
    public int UnderReviewCount { get; set; }
    public int ApprovedCount { get; set; }
    public int RejectedCount { get; set; }
}

public class AgentRequestItemViewModel
{
    public AgentApplication Application { get; set; } = null!;
    public ApplicationUser? User { get; set; }
}

public class AgentRequestDetailsViewModel
{
    public AgentApplication Application { get; set; } = null!;
    public ApplicationUser? User { get; set; }
}
