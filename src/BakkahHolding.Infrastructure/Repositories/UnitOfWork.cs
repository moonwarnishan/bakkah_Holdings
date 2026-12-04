using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Infrastructure.Data;

namespace BakkahHolding.Infrastructure.Repositories;

public class UnitOfWork : IUnitOfWork
{
    private readonly ApplicationDbContext _context;
    private bool _disposed;

    private IRepository<Property>? _properties;
    private IRepository<PropertyType>? _propertyTypes;
    private IRepository<PropertyCategory>? _propertyCategories;
    private IRepository<PropertyMainType>? _propertyMainTypes;
    private IRepository<PropertyImage>? _propertyImages;
    private IRepository<Agent>? _agents;
    private IRepository<Blog>? _blogs;
    private IRepository<BlogCategory>? _blogCategories;
    private IRepository<BlogTag>? _blogTags;
    private IRepository<Page>? _pages;
    private IRepository<Project>? _projects;
    private IRepository<Testimonial>? _testimonials;
    private IRepository<Contact>? _contacts;
    private IRepository<ContactReply>? _contactReplies;
    private IRepository<Setting>? _settings;
    private IRepository<Career>? _careers;
    private IRepository<FAQ>? _faqs;
    private IRepository<FAQCategory>? _faqCategories;
    private IRepository<Consult>? _consults;
    private IRepository<Country>? _countries;
    private IRepository<State>? _states;
    private IRepository<City>? _cities;
    private IRepository<FeaturedArea>? _featuredAreas;
    private IRepository<JobApplication>? _jobApplications;
    private IRepository<MediaFile>? _mediaFiles;
    private IRepository<MediaFolder>? _mediaFolders;
    private IRepository<FavoriteProperty>? _favoriteProperties;
    private IRepository<NewsletterSubscriber>? _newsletterSubscribers;
    private IRepository<AgentApplication>? _agentApplications;
    private IRepository<UserNotification>? _userNotifications;
    private IRepository<Message>? _messages;
    private IRepository<EmailTemplate>? _emailTemplates;
    private IRepository<Campaign>? _campaigns;
    private IRepository<Promotion>? _promotions;

    public UnitOfWork(ApplicationDbContext context)
    {
        _context = context;
    }

    public IRepository<Property> Properties =>
        _properties ??= new Repository<Property>(_context);

    public IRepository<PropertyType> PropertyTypes =>
        _propertyTypes ??= new Repository<PropertyType>(_context);

    public IRepository<PropertyCategory> PropertyCategories =>
        _propertyCategories ??= new Repository<PropertyCategory>(_context);

    public IRepository<PropertyMainType> PropertyMainTypes =>
        _propertyMainTypes ??= new Repository<PropertyMainType>(_context);

    public IRepository<PropertyImage> PropertyImages =>
        _propertyImages ??= new Repository<PropertyImage>(_context);

    public IRepository<Agent> Agents =>
        _agents ??= new Repository<Agent>(_context);

    public IRepository<Blog> Blogs =>
        _blogs ??= new Repository<Blog>(_context);

    public IRepository<BlogCategory> BlogCategories =>
        _blogCategories ??= new Repository<BlogCategory>(_context);

    public IRepository<BlogTag> BlogTags =>
        _blogTags ??= new Repository<BlogTag>(_context);

    public IRepository<Page> Pages =>
        _pages ??= new Repository<Page>(_context);

    public IRepository<Project> Projects =>
        _projects ??= new Repository<Project>(_context);

    public IRepository<Testimonial> Testimonials =>
        _testimonials ??= new Repository<Testimonial>(_context);

    public IRepository<Contact> Contacts =>
        _contacts ??= new Repository<Contact>(_context);
    public IRepository<ContactReply> ContactReplies =>
        _contactReplies ??= new Repository<ContactReply>(_context);

    public IRepository<Setting> Settings =>
        _settings ??= new Repository<Setting>(_context);

    public IRepository<Career> Careers =>
        _careers ??= new Repository<Career>(_context);

    public IRepository<FAQ> FAQs =>
        _faqs ??= new Repository<FAQ>(_context);

    public IRepository<FAQCategory> FAQCategories =>
        _faqCategories ??= new Repository<FAQCategory>(_context);

    public IRepository<Consult> Consults =>
        _consults ??= new Repository<Consult>(_context);

    public IRepository<Country> Countries =>
        _countries ??= new Repository<Country>(_context);

    public IRepository<State> States =>
        _states ??= new Repository<State>(_context);

    public IRepository<City> Cities =>
        _cities ??= new Repository<City>(_context);

    public IRepository<FeaturedArea> FeaturedAreas =>
        _featuredAreas ??= new Repository<FeaturedArea>(_context);

    public IRepository<JobApplication> JobApplications =>
        _jobApplications ??= new Repository<JobApplication>(_context);

    public IRepository<MediaFile> MediaFiles =>
        _mediaFiles ??= new Repository<MediaFile>(_context);

    public IRepository<MediaFolder> MediaFolders =>
        _mediaFolders ??= new Repository<MediaFolder>(_context);

    public IRepository<FavoriteProperty> FavoriteProperties =>
        _favoriteProperties ??= new Repository<FavoriteProperty>(_context);

    public IRepository<NewsletterSubscriber> NewsletterSubscribers =>
        _newsletterSubscribers ??= new Repository<NewsletterSubscriber>(_context);

    public IRepository<AgentApplication> AgentApplications =>
        _agentApplications ??= new Repository<AgentApplication>(_context);

    public IRepository<UserNotification> UserNotifications =>
        _userNotifications ??= new Repository<UserNotification>(_context);

    public IRepository<Message> Messages =>
        _messages ??= new Repository<Message>(_context);

    public IRepository<EmailTemplate> EmailTemplates =>
        _emailTemplates ??= new Repository<EmailTemplate>(_context);

    public IRepository<Campaign> Campaigns =>
        _campaigns ??= new Repository<Campaign>(_context);

    public IRepository<Promotion> Promotions =>
        _promotions ??= new Repository<Promotion>(_context);

    public async Task<int> SaveChangesAsync()
    {
        return await _context.SaveChangesAsync();
    }

    public void ClearTracking()
    {
        _context.ChangeTracker.Clear();
    }

    public async Task<IDbContextTransaction> BeginTransactionAsync()
    {
        return await _context.Database.BeginTransactionAsync();
    }

    public async Task ExecuteInTransactionAsync(Func<Task> action)
    {
        var strategy = _context.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await _context.Database.BeginTransactionAsync();
            await action();
            await transaction.CommitAsync();
        });
    }

    protected virtual void Dispose(bool disposing)
    {
        if (!_disposed && disposing)
        {
            _context.Dispose();
        }
        _disposed = true;
    }

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }
}
