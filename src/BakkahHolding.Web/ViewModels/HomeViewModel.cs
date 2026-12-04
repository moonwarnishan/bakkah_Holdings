using BakkahHolding.Domain.Entities;

namespace BakkahHolding.Web.ViewModels;

public class HomeViewModel
{
    public IEnumerable<Property> FeaturedProperties { get; set; } = new List<Property>();
    public IEnumerable<Property> LatestProperties { get; set; } = new List<Property>();
    public IEnumerable<PropertyType> PropertyTypes { get; set; } = new List<PropertyType>();
    public IEnumerable<PropertyMainType> PropertyMainTypes { get; set; } = new List<PropertyMainType>();
    public IEnumerable<Agent> FeaturedAgents { get; set; } = new List<Agent>();
    public IEnumerable<Testimonial> Testimonials { get; set; } = new List<Testimonial>();
    public IEnumerable<Blog> LatestBlogs { get; set; } = new List<Blog>();
    public IEnumerable<FeaturedArea> FeaturedAreas { get; set; } = new List<FeaturedArea>();
    public int TotalProperties { get; set; }
    public int TotalAgents { get; set; }
    public Property? PremiumProperty { get; set; }
    public Property? PrimeProperty { get; set; }
    public string? HeroBackgroundImage { get; set; }
    public BakkahHolding.Application.Interfaces.HeroMediaSettings Hero { get; set; } = new();
    public IEnumerable<ServiceItem> FeaturedServices { get; set; } = new List<ServiceItem>();
    public IEnumerable<TeamMember> TeamPreview { get; set; } = new List<TeamMember>();
}
