using BakkahHolding.Application.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Entities;

namespace BakkahHolding.Application.Services;

public class PropertyRequestService : IPropertyRequestService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly ILogger<PropertyRequestService> _logger;

    public PropertyRequestService(IUnitOfWork unitOfWork, ILogger<PropertyRequestService> logger)
    {
        _unitOfWork = unitOfWork;
        _logger = logger;
    }

    public async Task<(List<Property> Properties, int TotalItems, int PendingCount, int ApprovedCount)> GetPagedAsync(
        string? status, int page, int pageSize)
    {
        var query = _unitOfWork.Properties.Query()
            .Include(p => p.Agent)
            .Include(p => p.PropertyType)
            .Include(p => p.PropertyCategory)
            .Include(p => p.Images)
            .AsQueryable();

        if (status == "pending")
        {
            query = query.Where(p => !p.IsActive);
        }
        else if (status == "approved")
        {
            query = query.Where(p => p.IsActive);
        }

        var totalItems = await query.CountAsync();

        var properties = await query
            .OrderByDescending(p => !p.IsActive) // Pending first
            .ThenByDescending(p => p.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        var pendingCount = await _unitOfWork.Properties.CountAsync(p => !p.IsActive);
        var approvedCount = await _unitOfWork.Properties.CountAsync(p => p.IsActive);

        return (properties, totalItems, pendingCount, approvedCount);
    }

    public async Task<Property?> GetDetailsAsync(int id)
    {
        return await _unitOfWork.Properties.Query()
            .Include(p => p.Agent)
            .Include(p => p.PropertyType)
            .Include(p => p.PropertyCategory)
            .Include(p => p.Images.Where(i => !i.IsDeleted))
            .FirstOrDefaultAsync(p => p.Id == id);
    }

    public async Task<(bool Found, string? AgentEmail)> TryGetOwnerAgentEmailAsync(int id)
    {
        var property = await _unitOfWork.Properties.Query()
            .Include(p => p.Agent)
            .FirstOrDefaultAsync(p => p.Id == id);

        if (property == null)
        {
            return (false, null);
        }

        return (true, property.Agent?.Email);
    }

    public async Task<(bool Success, string Message)> ApproveAsync(int id, string? adminNotes, string? ownerUserId)
    {
        var property = await _unitOfWork.Properties.GetByIdAsync(id);
        if (property == null)
        {
            return (false, "Property not found.");
        }

        try
        {
            property.IsActive = true;
            property.AdminFeedback = adminNotes;
            property.UpdatedAt = DateTime.UtcNow;
            await _unitOfWork.Properties.UpdateAsync(property);

            if (!string.IsNullOrEmpty(ownerUserId))
            {
                var notification = new UserNotification
                {
                    UserId = ownerUserId,
                    Title = NotificationText.Make("notif.property.approved.title"),
                    Message = NotificationText.Make("notif.property.approved.message", property.Title),
                    Type = NotificationType.PropertyApproved,
                    ActionUrl = BakkahHolding.Application.Common.PropertyUrl.For(property)
                };
                await _unitOfWork.UserNotifications.AddAsync(notification);
            }

            await _unitOfWork.SaveChangesAsync();

            _logger.LogInformation("Property {PropertyId} approved", id);

            return (true, "Property approved and published successfully.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error approving property {PropertyId}", id);
            return (false, "An error occurred while approving the property.");
        }
    }

    public async Task<(bool Success, string Message)> SendSuggestionAsync(int id, string? suggestion, string? ownerUserId)
    {
        var property = await _unitOfWork.Properties.GetByIdAsync(id);
        if (property == null)
        {
            return (false, "Property not found.");
        }

        if (string.IsNullOrWhiteSpace(suggestion))
        {
            return (false, "Please provide a suggestion.");
        }

        try
        {
            property.AdminFeedback = suggestion;
            property.UpdatedAt = DateTime.UtcNow;
            await _unitOfWork.Properties.UpdateAsync(property);

            if (!string.IsNullOrEmpty(ownerUserId))
            {
                var notification = new UserNotification
                {
                    UserId = ownerUserId,
                    Title = NotificationText.Make("notif.property.feedback.title"),
                    Message = NotificationText.Make("notif.property.feedback.message", property.Title),
                    Type = NotificationType.PropertyFeedback,
                    ActionUrl = $"/User/Properties/Edit/{property.Id}"
                };
                await _unitOfWork.UserNotifications.AddAsync(notification);
            }

            await _unitOfWork.SaveChangesAsync();

            _logger.LogInformation("Suggestion sent for property {PropertyId}", id);

            return (true, "Suggestion sent to the property owner.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error sending suggestion for property {PropertyId}", id);
            return (false, "An error occurred while sending the suggestion.");
        }
    }

    public async Task<(bool Success, string Message)> RejectAsync(int id, string? reviewerUserName, string? rejectionReason, string? ownerUserId)
    {
        var property = await _unitOfWork.Properties.GetByIdAsync(id);
        if (property == null)
        {
            return (false, "Property not found.");
        }

        if (string.IsNullOrWhiteSpace(rejectionReason))
        {
            return (false, "Please provide a rejection reason.");
        }

        try
        {
            // Soft delete the property
            property.IsDeleted = true;
            property.DeletedAt = DateTime.UtcNow;
            property.DeletedBy = reviewerUserName;
            property.AdminFeedback = $"Rejected: {rejectionReason}";
            await _unitOfWork.Properties.UpdateAsync(property);

            if (!string.IsNullOrEmpty(ownerUserId))
            {
                var notification = new UserNotification
                {
                    UserId = ownerUserId,
                    Title = NotificationText.Make("notif.property.rejected.title"),
                    Message = NotificationText.Make("notif.property.rejected.message", property.Title, rejectionReason),
                    Type = NotificationType.PropertyRejected,
                    ActionUrl = "/User/Properties"
                };
                await _unitOfWork.UserNotifications.AddAsync(notification);
            }

            await _unitOfWork.SaveChangesAsync();

            _logger.LogInformation("Property {PropertyId} rejected. Reason: {Reason}", id, rejectionReason);

            return (true, "Property rejected and owner notified.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error rejecting property {PropertyId}", id);
            return (false, "An error occurred while rejecting the property.");
        }
    }
}
