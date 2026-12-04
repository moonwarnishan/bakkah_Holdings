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
[HasPermission(Permissions.Properties.Approve)]
public class PropertyRequestsController : Controller
{
    private readonly IPropertyRequestService _propertyRequestService;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly ILogger<PropertyRequestsController> _logger;

    public PropertyRequestsController(
        IPropertyRequestService propertyRequestService,
        UserManager<ApplicationUser> userManager,
        ILogger<PropertyRequestsController> logger)
    {
        _propertyRequestService = propertyRequestService;
        _userManager = userManager;
        _logger = logger;
    }

    public async Task<IActionResult> Index(string? status, int page = 1)
    {
        const int pageSize = 10;

        var (properties, totalItems, pendingCount, approvedCount) = await _propertyRequestService.GetPagedAsync(status, page, pageSize);
        var totalPages = (int)Math.Ceiling(totalItems / (double)pageSize);

        // Get users linked to agents (via agent email)
        var agentEmails = properties.Where(p => p.Agent?.Email != null).Select(p => p.Agent!.Email!).Distinct().ToList();
        var users = await _userManager.Users.Where(u => agentEmails.Contains(u.Email!)).ToDictionaryAsync(u => u.Email!);

        var model = new PropertyRequestsListViewModel
        {
            Properties = properties.Select(p => new PropertyRequestItemViewModel
            {
                Property = p,
                Agent = p.Agent,
                User = p.Agent?.Email != null ? users.GetValueOrDefault(p.Agent.Email) : null
            }).ToList(),
            StatusFilter = status,
            CurrentPage = page,
            TotalPages = totalPages,
            TotalItems = totalItems,
            PendingCount = pendingCount,
            ApprovedCount = approvedCount
        };

        return View(model);
    }

    [HttpGet]
    public async Task<IActionResult> GetPropertyDetails(int id)
    {
        var property = await _propertyRequestService.GetDetailsAsync(id);

        if (property == null)
        {
            return Json(new { success = false, message = "Property not found." });
        }

        // Get user info through agent email
        ApplicationUser? user = null;
        if (property.Agent?.Email != null)
        {
            user = await _userManager.FindByEmailAsync(property.Agent.Email);
        }

        return Json(new
        {
            success = true,
            property = new
            {
                property.Id,
                property.Title,
                property.Slug,
                property.Description,
                property.Price,
                property.PriceLabel,
                property.FeaturedImage,
                property.Address,
                property.City,
                property.State,
                property.ZipCode,
                property.Country,
                property.Latitude,
                property.Longitude,
                property.Bedrooms,
                property.Bathrooms,
                property.Garages,
                property.Area,
                property.AreaUnit,
                property.YearBuilt,
                property.VideoUrl,
                property.VirtualTourUrl,
                property.Facilities,
                property.IsFeatured,
                property.IsActive,
                property.IsVerified,
                Status = property.Status.ToString(),
                PropertyType = property.PropertyType?.Name,
                PropertyTypeId = property.PropertyTypeId,
                PropertyCategory = property.PropertyCategory?.Name,
                PropertyCategoryId = property.PropertyCategoryId,
                property.AgentId,
                Images = property.Images?.Select(i => new { i.Id, i.ImagePath, i.Caption, i.IsFeatured }).ToList(),
                ImageCount = property.Images?.Count ?? 0,
                CreatedAt = property.CreatedAt.ToString("MMM dd, yyyy HH:mm"),
                UpdatedAt = property.UpdatedAt?.ToString("MMM dd, yyyy HH:mm"),
                property.AdminFeedback
            },
            agent = property.Agent != null ? new
            {
                property.Agent.Id,
                property.Agent.Name,
                property.Agent.Email,
                property.Agent.Phone,
                property.Agent.Photo
            } : null,
            user = user != null ? new
            {
                user.Id,
                user.Email,
                user.FirstName,
                user.LastName,
                user.PhoneNumber,
                user.ProfilePhoto
            } : null
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Approve(int id, string? adminNotes)
    {
        _logger.LogInformation("Admin approving property {PropertyId}", id);

        var (found, agentEmail) = await _propertyRequestService.TryGetOwnerAgentEmailAsync(id);
        if (!found)
        {
            return Json(new { success = false, message = "Property not found." });
        }

        var ownerUserId = await ResolveOwnerUserIdAsync(agentEmail);
        var (success, message) = await _propertyRequestService.ApproveAsync(id, adminNotes, ownerUserId);

        if (success)
        {
            var currentUser = await _userManager.GetUserAsync(User);
            _logger.LogInformation("Property {PropertyId} approved by admin {AdminId}", id, currentUser?.Id);
        }
        else
        {
            _logger.LogError("Error approving property {PropertyId}: {Message}", id, message);
        }

        return Json(new { success, message });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SendSuggestion(int id, string suggestion)
    {
        _logger.LogInformation("Admin sending suggestion for property {PropertyId}", id);

        var (found, agentEmail) = await _propertyRequestService.TryGetOwnerAgentEmailAsync(id);
        if (!found)
        {
            return Json(new { success = false, message = "Property not found." });
        }

        var ownerUserId = await ResolveOwnerUserIdAsync(agentEmail);
        var (success, message) = await _propertyRequestService.SendSuggestionAsync(id, suggestion, ownerUserId);

        if (success)
        {
            var currentUser = await _userManager.GetUserAsync(User);
            _logger.LogInformation("Suggestion sent for property {PropertyId} by admin {AdminId}", id, currentUser?.Id);
        }

        return Json(new { success, message });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Reject(int id, string rejectionReason)
    {
        _logger.LogInformation("Admin rejecting property {PropertyId}", id);

        var (found, agentEmail) = await _propertyRequestService.TryGetOwnerAgentEmailAsync(id);
        if (!found)
        {
            return Json(new { success = false, message = "Property not found." });
        }

        var ownerUserId = await ResolveOwnerUserIdAsync(agentEmail);
        var currentUser = await _userManager.GetUserAsync(User);
        var (success, message) = await _propertyRequestService.RejectAsync(id, currentUser?.UserName, rejectionReason, ownerUserId);

        if (success)
        {
            _logger.LogInformation("Property {PropertyId} rejected by admin {AdminId}. Reason: {Reason}", id, currentUser?.Id, rejectionReason);
        }

        return Json(new { success, message });
    }

    private async Task<string?> ResolveOwnerUserIdAsync(string? agentEmail)
    {
        if (string.IsNullOrEmpty(agentEmail))
        {
            return null;
        }

        var ownerUser = await _userManager.FindByEmailAsync(agentEmail);
        return ownerUser?.Id;
    }
}

public class PropertyRequestsListViewModel
{
    public List<PropertyRequestItemViewModel> Properties { get; set; } = new();
    public string? StatusFilter { get; set; }
    public int CurrentPage { get; set; }
    public int TotalPages { get; set; }
    public int TotalItems { get; set; }
    public int PendingCount { get; set; }
    public int ApprovedCount { get; set; }
}

public class PropertyRequestItemViewModel
{
    public Property Property { get; set; } = null!;
    public BakkahHolding.Domain.Entities.Agent? Agent { get; set; }
    public ApplicationUser? User { get; set; }
}
