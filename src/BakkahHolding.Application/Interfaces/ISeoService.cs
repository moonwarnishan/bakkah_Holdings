namespace BakkahHolding.Application.Interfaces;

public interface ISeoService
{
    SeoData GetDefaultSeo();

    /// <summary>
    /// SEO for a page whose controller sets no SeoData: its own title/description and a canonical URL
    /// of its own path (not the homepage, which told Google every such page was a homepage duplicate).
    /// </summary>
    SeoData GetPageSeo(string? title, string? description, string path, string? image = null);
    SeoData GetPropertySeo(PropertySeoInput property);
    SeoData GetAgentSeo(AgentSeoInput agent);
    SeoData GetBlogSeo(BlogSeoInput blog);
    SeoData GetPageSeo(string title, string? description = null, string? image = null);
    SeoData GetProjectSeo(ProjectSeoInput project);
    string GeneratePropertySchema(PropertySchemaInput property);
    string GenerateOrganizationSchema();
    string GenerateLocalBusinessSchema();
    string GenerateWebSiteSchema();
    string GenerateBreadcrumbSchema(List<BreadcrumbItem> items);
    string GenerateArticleSchema(BlogSeoInput blog);
    string GenerateFAQSchema(List<FAQSchemaItem> faqs);
    string GenerateProjectSchema(ProjectSchemaInput project);
    string GeneratePersonSchema(AgentSeoInput agent);
    string GenerateAggregateRatingSchema(string itemName, double ratingValue, int reviewCount);
    string GenerateCollectionPageSchema(string name, string description, int numberOfItems);
}

public class SeoData
{
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Keywords { get; set; } = string.Empty;
    public string CanonicalUrl { get; set; } = string.Empty;
    public string OgTitle { get; set; } = string.Empty;
    public string OgDescription { get; set; } = string.Empty;
    public string OgImage { get; set; } = string.Empty;
    public string OgType { get; set; } = "website";
    public string OgUrl { get; set; } = string.Empty;
    public string TwitterCard { get; set; } = "summary_large_image";
    public string TwitterTitle { get; set; } = string.Empty;
    public string TwitterDescription { get; set; } = string.Empty;
    public string TwitterImage { get; set; } = string.Empty;
    public string Robots { get; set; } = "index, follow";
    public string Author { get; set; } = string.Empty;
    public string Language { get; set; } = "en";
    public string Region { get; set; } = "BD";
    /// <summary>Twitter/X handle of the site (e.g. "@handle") for the twitter:site meta tag; empty when not configured.</summary>
    public string TwitterSite { get; set; } = string.Empty;
}

public class PropertySeoInput
{
    public int Id { get; set; }
    public string? Slug { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string? Address { get; set; }
    public string? City { get; set; }
    public string? State { get; set; }
    public decimal Price { get; set; }
    public int Bedrooms { get; set; }
    public int Bathrooms { get; set; }
    public decimal? Area { get; set; }
    public string? AreaUnit { get; set; }
    public string? FeaturedImage { get; set; }
    public string? PropertyType { get; set; }
    public string? Category { get; set; }
    public string? AgentName { get; set; }
}

public class AgentSeoInput
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string? Photo { get; set; }
    public string? Phone { get; set; }
    public string? Email { get; set; }
}

public class BlogSeoInput
{
    public int Id { get; set; }
    public string Slug { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string? Excerpt { get; set; }
    public string? Content { get; set; }
    public string? FeaturedImage { get; set; }
    public string? Author { get; set; }
    public string? Category { get; set; }
    public DateTime? PublishedAt { get; set; }
    public DateTime? ModifiedAt { get; set; }
}

public class PropertySchemaInput : PropertySeoInput
{
    public string Url { get; set; } = string.Empty;
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
}

public class BreadcrumbItem
{
    public string Name { get; set; } = string.Empty;
    public string Url { get; set; } = string.Empty;
}

public class ProjectSeoInput
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string? FeaturedImage { get; set; }
    public string? Location { get; set; }
    public string? Developer { get; set; }
    public string? Status { get; set; }
    public decimal? StartingPrice { get; set; }
}

public class ProjectSchemaInput : ProjectSeoInput
{
    public string Url { get; set; } = string.Empty;
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public DateTime? CompletionDate { get; set; }
    public int? TotalUnits { get; set; }
}

public class FAQSchemaItem
{
    public string Question { get; set; } = string.Empty;
    public string Answer { get; set; } = string.Empty;
}
