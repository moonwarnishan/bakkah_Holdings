using Microsoft.Extensions.DependencyInjection;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Application.Services;
using BakkahHolding.Application.Modules;

namespace BakkahHolding.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplicationServices(this IServiceCollection services)
    {
        services.AddScoped<IPropertyService, PropertyService>();
        services.AddScoped<IAgentService, AgentService>();
        services.AddScoped<IBlogService, BlogService>();
        services.AddScoped<IProjectService, ProjectService>();
        services.AddScoped<ITestimonialService, TestimonialService>();
        services.AddScoped<IContactService, ContactService>();
        services.AddScoped<IContactInboxService, ContactInboxService>();
        services.AddScoped<IPageService, PageService>();
        services.AddScoped<ICareerService, CareerService>();
        services.AddScoped<IFAQService, FAQService>();
        services.AddScoped<IConsultService, ConsultService>();
        services.AddScoped<IBlogCategoryService, BlogCategoryService>();
        services.AddScoped<IBlogTagService, BlogTagService>();
        services.AddScoped<ISettingsService, SettingsService>();
        services.AddScoped<INewsletterSubscriberService, NewsletterSubscriberService>();
        services.AddScoped<IFeaturedAreaService, FeaturedAreaService>();
        services.AddScoped<IPromotionService, PromotionService>();
        services.AddScoped<ICampaignService, CampaignService>();
        services.AddScoped<IEmailTemplateService, EmailTemplateService>();
        services.AddScoped<ILocationService, LocationService>();
        services.AddScoped<IAdminDashboardService, AdminDashboardService>();
        services.AddScoped<ISitemapService, SitemapService>();
        services.AddScoped<IAgentApplicationService, AgentApplicationService>();
        services.AddScoped<IUserDashboardService, UserDashboardService>();
        services.AddScoped<IUserMessageService, UserMessageService>();
        services.AddScoped<IUserPropertyService, UserPropertyService>();
        services.AddScoped<IAgentRequestService, AgentRequestService>();
        services.AddScoped<IPropertyRequestService, PropertyRequestService>();
        services.AddScoped<IAgentDashboardService, AgentDashboardService>();
        services.AddScoped<IAgentInquiryService, AgentInquiryService>();
        services.AddScoped<IAgentMessageService, AgentMessageService>();
        services.AddScoped<IAgentPropertyService, AgentPropertyService>();

        // Email validation service for spam/disposable email detection
        services.AddSingleton<IEmailValidationService, EmailValidationService>();

        // SEO service for meta tags, Open Graph, Twitter Cards, and structured data
        services.AddScoped<ISeoService, SeoService>();

        // Image service for WebP conversion and optimization
        services.AddScoped<IImageService, ImageService>();

        // Slug generation shared by every admin controller that needs a unique,
        // URL-safe identifier (blogs, pages, projects, agents, featured areas, ...)
        services.AddScoped<ISlugService, SlugService>();

        // Foundation: cached strongly typed site configuration, secret protection, money formatting
        services.AddMemoryCache();
        services.AddSingleton<ISecretProtector, DataProtectionSecretProtector>();
        services.AddScoped<ISiteSettings, SiteSettings>();
        services.AddScoped<IMoneyFormatter, MoneyFormatter>();

        // Module agents register their own services in DependencyInjection.Modules/<Module>Module.cs
        services.AddApplicationModules();

        return services;
    }
}
