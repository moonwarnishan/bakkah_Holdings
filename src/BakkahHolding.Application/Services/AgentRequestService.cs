using BakkahHolding.Application.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Entities;

namespace BakkahHolding.Application.Services;

public class AgentRequestService : IAgentRequestService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly ILogger<AgentRequestService> _logger;

    public AgentRequestService(IUnitOfWork unitOfWork, ILogger<AgentRequestService> logger)
    {
        _unitOfWork = unitOfWork;
        _logger = logger;
    }

    public async Task<(List<AgentApplication> Applications, int TotalItems, int PendingCount, int UnderReviewCount, int ApprovedCount, int RejectedCount)>
        GetPagedApplicationsAsync(AgentApplicationStatus? status, int page, int pageSize)
    {
        var query = _unitOfWork.AgentApplications.Query();

        if (status.HasValue)
        {
            query = query.Where(a => a.Status == status);
        }

        var totalItems = await query.CountAsync();

        var applications = await query
            .OrderByDescending(a => a.Status == AgentApplicationStatus.Pending)
            .ThenByDescending(a => a.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        var pendingCount = await _unitOfWork.AgentApplications.CountAsync(a => a.Status == AgentApplicationStatus.Pending);
        var underReviewCount = await _unitOfWork.AgentApplications.CountAsync(a => a.Status == AgentApplicationStatus.UnderReview);
        var approvedCount = await _unitOfWork.AgentApplications.CountAsync(a => a.Status == AgentApplicationStatus.Approved);
        var rejectedCount = await _unitOfWork.AgentApplications.CountAsync(a => a.Status == AgentApplicationStatus.Rejected);

        return (applications, totalItems, pendingCount, underReviewCount, approvedCount, rejectedCount);
    }

    public async Task<AgentApplication?> GetApplicationByIdAsync(int id)
    {
        return await _unitOfWork.AgentApplications.GetByIdAsync(id);
    }

    public async Task<(bool Success, string Message)> MarkUnderReviewAsync(int id)
    {
        var application = await _unitOfWork.AgentApplications.GetByIdAsync(id);
        if (application == null)
        {
            return (false, "Application not found.");
        }

        application.Status = AgentApplicationStatus.UnderReview;
        await _unitOfWork.AgentApplications.UpdateAsync(application);
        await _unitOfWork.SaveChangesAsync();

        return (true, "Application marked as under review.");
    }

    public async Task<(bool Success, string Message, int? AgentId)> ApproveAsync(int id, string? reviewerId, string? adminNotes)
    {
        var application = await _unitOfWork.AgentApplications.GetByIdAsync(id);
        if (application == null)
        {
            _logger.LogWarning("Agent application {ApplicationId} not found for approval", id);
            return (false, "Application not found.", null);
        }

        try
        {
            application.Status = AgentApplicationStatus.Approved;
            application.AdminNotes = adminNotes;
            application.ReviewedAt = DateTime.UtcNow;
            application.ReviewedByUserId = reviewerId;
            await _unitOfWork.AgentApplications.UpdateAsync(application);

            var existingAgent = await _unitOfWork.Agents.FirstOrDefaultAsync(a => a.Email == application.Email);
            if (existingAgent == null)
            {
                existingAgent = new Agent
                {
                    Name = application.FullName,
                    Email = application.Email,
                    Phone = application.PhoneNumber,
                    Address = application.Address,
                    Photo = application.ProfilePhoto,
                    Bio = application.Bio,
                    LicenseNumber = application.LicenseNumber,
                    Specialization = application.Specialization,
                    Slug = await GenerateUniqueSlugAsync(application.FullName),
                    IsActive = true
                };
                await _unitOfWork.Agents.AddAsync(existingAgent);
                await _unitOfWork.SaveChangesAsync();

                _logger.LogInformation("Agent profile created with ID {AgentId} for application {ApplicationId}", existingAgent.Id, id);
            }
            else
            {
                existingAgent.Name = application.FullName;
                existingAgent.Phone = application.PhoneNumber;
                existingAgent.Address = application.Address;
                existingAgent.Photo = application.ProfilePhoto ?? existingAgent.Photo;
                // an owner profile becoming a real agent: drop the owner marker so they appear in agent lists
                existingAgent.Bio = application.Bio
                    ?? (BakkahHolding.Application.Common.PublicAgentFilter.IsOwnerProfile(existingAgent.Bio) ? null : existingAgent.Bio);
                existingAgent.LicenseNumber = application.LicenseNumber ?? existingAgent.LicenseNumber;
                existingAgent.Specialization = application.Specialization ?? existingAgent.Specialization;
                existingAgent.IsActive = true;
                await _unitOfWork.Agents.UpdateAsync(existingAgent);
                await _unitOfWork.SaveChangesAsync();

                _logger.LogInformation("Agent profile {AgentId} updated for application {ApplicationId}", existingAgent.Id, id);
            }

            var notification = new UserNotification
            {
                UserId = application.UserId,
                Title = NotificationText.Make("notif.agentApplication.approved.title"),
                Message = NotificationText.Make("notif.agentApplication.approved.message"),
                Type = NotificationType.AgentApplicationApproved,
                ActionUrl = "/Admin/Properties"
            };
            await _unitOfWork.UserNotifications.AddAsync(notification);
            await _unitOfWork.SaveChangesAsync();

            _logger.LogInformation("Agent application {ApplicationId} approved by admin {AdminId}", id, reviewerId);

            return (true, "Application approved successfully. User has been granted agent privileges.", existingAgent.Id);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error approving agent application {ApplicationId}", id);
            return (false, "An error occurred while approving the application.", null);
        }
    }

    public async Task<(bool Success, string Message)> RejectAsync(int id, string? reviewerId, string? rejectionReason, string? adminNotes)
    {
        var application = await _unitOfWork.AgentApplications.GetByIdAsync(id);
        if (application == null)
        {
            _logger.LogWarning("Agent application {ApplicationId} not found for rejection", id);
            return (false, "Application not found.");
        }

        if (string.IsNullOrWhiteSpace(rejectionReason))
        {
            _logger.LogWarning("Rejection reason not provided for application {ApplicationId}", id);
            return (false, "Please provide a rejection reason.");
        }

        try
        {
            application.Status = AgentApplicationStatus.Rejected;
            application.RejectionReason = rejectionReason;
            application.AdminNotes = adminNotes;
            application.ReviewedAt = DateTime.UtcNow;
            application.ReviewedByUserId = reviewerId;
            await _unitOfWork.AgentApplications.UpdateAsync(application);

            var notification = new UserNotification
            {
                UserId = application.UserId,
                Title = NotificationText.Make("notif.agentApplication.rejected.title"),
                Message = NotificationText.Make("notif.agentApplication.rejected.message", rejectionReason),
                Type = NotificationType.AgentApplicationRejected,
                ActionUrl = "/User/AgentApplication"
            };
            await _unitOfWork.UserNotifications.AddAsync(notification);
            await _unitOfWork.SaveChangesAsync();

            _logger.LogInformation("Agent application {ApplicationId} rejected by admin {AdminId}. Reason: {Reason}", id, reviewerId, rejectionReason);

            return (true, "Application rejected. User has been notified.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error rejecting agent application {ApplicationId}", id);
            return (false, "An error occurred while rejecting the application.");
        }
    }

    private async Task<string> GenerateUniqueSlugAsync(string name)
    {
        var baseSlug = name.ToLower()
            .Replace(" ", "-")
            .Replace("'", "")
            .Replace("\"", "");
        baseSlug = System.Text.RegularExpressions.Regex.Replace(baseSlug, @"[^a-z0-9\-]", "");

        var slug = baseSlug;
        var counter = 1;
        while (await _unitOfWork.Agents.Query().IgnoreQueryFilters().AnyAsync(a => a.Slug == slug))
        {
            slug = $"{baseSlug}-{counter++}";
        }
        return slug;
    }
}
