using BakkahHolding.Application.DTOs;

namespace BakkahHolding.Application.Interfaces;

public interface ISitemapService
{
    Task<IEnumerable<string?>> GetActivePageSlugsAsync();
    Task<IEnumerable<SitemapPropertyDto>> GetActivePropertiesAsync();
    Task<IEnumerable<SitemapAgentDto>> GetActiveAgentsAsync();
    Task<IEnumerable<SitemapProjectDto>> GetActiveProjectsAsync();
    Task<IEnumerable<SitemapBlogDto>> GetPublishedBlogsAsync();
}
