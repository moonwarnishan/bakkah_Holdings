using Microsoft.EntityFrameworkCore;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Entities;

namespace BakkahHolding.Application.Services;

public class AgentInquiryService : IAgentInquiryService
{
    private readonly IUnitOfWork _unitOfWork;

    public AgentInquiryService(IUnitOfWork unitOfWork)
    {
        _unitOfWork = unitOfWork;
    }

    public async Task<(Agent Agent, bool WasCreated)> GetOrCreateAgentProfileAsync(string? firstName, string? lastName, string? email, string? phone)
    {
        var agent = await _unitOfWork.Agents.FirstOrDefaultAsync(a => a.Email == email);

        if (agent != null)
        {
            return (agent, false);
        }

        agent = new Agent
        {
            Name = $"{firstName} {lastName}".Trim(),
            Email = email ?? "",
            Phone = phone ?? "",
            Slug = GenerateAgentSlug($"{firstName} {lastName}"),
            IsActive = true
        };

        await _unitOfWork.Agents.AddAsync(agent);
        await _unitOfWork.SaveChangesAsync();

        return (agent, true);
    }

    public async Task<(List<Contact> Inquiries, int TotalItems, int TotalPages)> GetInquiriesAsync(int agentId, bool? isRead, int page, int pageSize)
    {
        var query = _unitOfWork.Contacts.Query()
            .Include(c => c.Property)
            .Where(c => c.AgentId == agentId)
            .AsQueryable();

        if (isRead.HasValue)
        {
            query = query.Where(c => c.IsRead == isRead);
        }

        var totalItems = await query.CountAsync();
        var totalPages = (int)Math.Ceiling(totalItems / (double)pageSize);

        var inquiries = await query
            .OrderByDescending(c => c.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        return (inquiries, totalItems, totalPages);
    }

    public async Task<Contact?> GetInquiryAndMarkReadAsync(int id, int agentId)
    {
        var inquiry = await _unitOfWork.Contacts.Query()
            .Include(c => c.Property)
            .FirstOrDefaultAsync(c => c.Id == id && c.AgentId == agentId);

        if (inquiry == null)
        {
            return null;
        }

        if (!inquiry.IsRead)
        {
            inquiry.IsRead = true;
            inquiry.ReadAt = DateTime.UtcNow;
            await _unitOfWork.SaveChangesAsync();
        }

        return inquiry;
    }

    public async Task MarkAsReadAsync(int id, int agentId)
    {
        var inquiry = await _unitOfWork.Contacts.FirstOrDefaultAsync(c => c.Id == id && c.AgentId == agentId);

        if (inquiry != null && !inquiry.IsRead)
        {
            inquiry.IsRead = true;
            inquiry.ReadAt = DateTime.UtcNow;
            await _unitOfWork.SaveChangesAsync();
        }
    }

    public async Task<bool> DeleteInquiryAsync(int id, int agentId, string? deletedBy)
    {
        var inquiry = await _unitOfWork.Contacts.FirstOrDefaultAsync(c => c.Id == id && c.AgentId == agentId);

        if (inquiry == null)
        {
            return false;
        }

        inquiry.IsDeleted = true;
        inquiry.DeletedAt = DateTime.UtcNow;
        inquiry.DeletedBy = deletedBy;
        await _unitOfWork.SaveChangesAsync();

        return true;
    }

    private static string GenerateAgentSlug(string name)
    {
        var slug = name.ToLower()
            .Replace(" ", "-")
            .Replace("'", "")
            .Replace("\"", "");
        return System.Text.RegularExpressions.Regex.Replace(slug, @"[^a-z0-9\-]", "");
    }
}
