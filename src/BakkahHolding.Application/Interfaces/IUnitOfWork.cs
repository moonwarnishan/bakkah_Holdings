using Microsoft.EntityFrameworkCore.Storage;
using BakkahHolding.Domain.Entities;

namespace BakkahHolding.Application.Interfaces;

public interface IUnitOfWork : IDisposable
{
    IRepository<Property> Properties { get; }
    IRepository<PropertyType> PropertyTypes { get; }
    IRepository<PropertyCategory> PropertyCategories { get; }
    IRepository<PropertyMainType> PropertyMainTypes { get; }
    IRepository<PropertyImage> PropertyImages { get; }
    IRepository<Agent> Agents { get; }
    IRepository<Blog> Blogs { get; }
    IRepository<BlogCategory> BlogCategories { get; }
    IRepository<BlogTag> BlogTags { get; }
    IRepository<Page> Pages { get; }
    IRepository<Project> Projects { get; }
    IRepository<Testimonial> Testimonials { get; }
    IRepository<Contact> Contacts { get; }
    IRepository<ContactReply> ContactReplies { get; }
    IRepository<Setting> Settings { get; }
    IRepository<Career> Careers { get; }
    IRepository<FAQ> FAQs { get; }
    IRepository<FAQCategory> FAQCategories { get; }
    IRepository<Consult> Consults { get; }
    IRepository<Country> Countries { get; }
    IRepository<State> States { get; }
    IRepository<City> Cities { get; }
    IRepository<FeaturedArea> FeaturedAreas { get; }
    IRepository<JobApplication> JobApplications { get; }
    IRepository<MediaFile> MediaFiles { get; }
    IRepository<MediaFolder> MediaFolders { get; }
    IRepository<FavoriteProperty> FavoriteProperties { get; }
    IRepository<NewsletterSubscriber> NewsletterSubscribers { get; }
    IRepository<AgentApplication> AgentApplications { get; }
    IRepository<UserNotification> UserNotifications { get; }
    IRepository<Message> Messages { get; }
    IRepository<EmailTemplate> EmailTemplates { get; }
    IRepository<Campaign> Campaigns { get; }
    IRepository<Promotion> Promotions { get; }

    Task<int> SaveChangesAsync();

    // Clears the change tracker's local cache — used after a save fails (e.g. a unique
    // constraint race) so a stale/failed tracked entity doesn't get resubmitted on the
    // next SaveChangesAsync call in the same request.
    void ClearTracking();

    // Starts a database transaction for multi-step writes that must succeed or fail together.
    // NOTE: the DbContext is configured with EnableRetryOnFailure, and EF Core refuses a bare
    // user-initiated transaction under a retrying execution strategy. Prefer
    // ExecuteInTransactionAsync, which runs the whole unit through the strategy.
    Task<IDbContextTransaction> BeginTransactionAsync();

    // Runs <paramref name="action"/> inside a transaction that is itself executed through the
    // provider's execution strategy, so transient SQL Server failures retry the entire block
    // instead of throwing "does not support user-initiated transactions" or a half-done write.
    Task ExecuteInTransactionAsync(Func<Task> action);
}
