namespace BakkahHolding.Application.DTOs;

public class SitemapPropertyDto
{
    public int Id { get; set; }
    public string? Slug { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? FeaturedImage { get; set; }
    public DateTime LastMod { get; set; }
}

public class SitemapAgentDto
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Photo { get; set; }
    public DateTime LastMod { get; set; }
}

public class SitemapProjectDto
{
    public int Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? FeaturedImage { get; set; }
    public DateTime LastMod { get; set; }
}

public class SitemapBlogDto
{
    public int Id { get; set; }
    public string? Slug { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? FeaturedImage { get; set; }
    public DateTime? LastMod { get; set; }
}
