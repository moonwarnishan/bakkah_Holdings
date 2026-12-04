using Microsoft.EntityFrameworkCore;
using BakkahHolding.Application.DTOs;
using BakkahHolding.Application.Interfaces;

namespace BakkahHolding.Application.Services;

public class SitemapService : ISitemapService
{
    private readonly IUnitOfWork _unitOfWork;

    private readonly IAgentRoleLookup _agentRoles;

    public SitemapService(IUnitOfWork unitOfWork, IAgentRoleLookup agentRoles)
    {
        _unitOfWork = unitOfWork;
        _agentRoles = agentRoles;
    }

    public async Task<IEnumerable<string?>> GetActivePageSlugsAsync()
    {
        return await _unitOfWork.Pages.Query()
            .Where(p => p.IsActive && !p.IsDeleted)
            .Select(p => p.Slug)
            .ToListAsync();
    }

    public async Task<IEnumerable<SitemapPropertyDto>> GetActivePropertiesAsync()
    {
        return await _unitOfWork.Properties.Query()
            .Where(p => p.IsActive && !p.IsDeleted)
            .Select(p => new SitemapPropertyDto
            {
                Id = p.Id,
                Slug = p.Slug,
                Title = p.Title,
                FeaturedImage = p.FeaturedImage,
                LastMod = p.UpdatedAt ?? p.CreatedAt
            })
            .ToListAsync();
    }

    public async Task<IEnumerable<SitemapAgentDto>> GetActiveAgentsAsync()
    {
        var rows = await _unitOfWork.Agents.Query()
            .Where(a => a.IsActive && !a.IsDeleted)
            .Select(a => new { a.Id, a.Name, a.Email, a.Phone, a.WhatsApp, a.Bio, a.Photo, LastMod = a.UpdatedAt ?? a.CreatedAt })
            .ToListAsync();

        var agentEmails = await _agentRoles.GetAgentRoleEmailsAsync();

        // hidden (internal/test) agent profiles are not public pages, so they are not in the sitemap either
        return rows
            .Where(a => !BakkahHolding.Application.Common.PublicAgentFilter.IsOwnerOnly(a.Bio, a.Email, agentEmails)
                && BakkahHolding.Application.Common.PublicAgentFilter.IsPubliclyVisible(a.Name, a.Email, a.Phone, a.WhatsApp))
            .Select(a => new SitemapAgentDto { Id = a.Id, Name = a.Name, Photo = a.Photo, LastMod = a.LastMod })
            .ToList();
    }

    public async Task<IEnumerable<SitemapProjectDto>> GetActiveProjectsAsync()
    {
        return await _unitOfWork.Projects.Query()
            .Where(p => p.IsActive && !p.IsDeleted)
            .Select(p => new SitemapProjectDto
            {
                Id = p.Id,
                Title = p.Title,
                FeaturedImage = p.FeaturedImage,
                LastMod = p.UpdatedAt ?? p.CreatedAt
            })
            .ToListAsync();
    }

    public async Task<IEnumerable<SitemapBlogDto>> GetPublishedBlogsAsync()
    {
        return await _unitOfWork.Blogs.Query()
            .Where(b => b.IsPublished && !b.IsDeleted)
            .Select(b => new SitemapBlogDto
            {
                Id = b.Id,
                Slug = b.Slug,
                Title = b.Title,
                FeaturedImage = b.FeaturedImage,
                LastMod = b.UpdatedAt ?? b.PublishedAt
            })
            .ToListAsync();
    }
}
