using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using BakkahHolding.Domain.Common;
using BakkahHolding.Domain.Entities;

namespace BakkahHolding.Infrastructure.Data;

public class ApplicationDbContext : IdentityDbContext<ApplicationUser>
{
    public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
        : base(options)
    {
    }

    // Override SaveChanges to handle UpdatedAt timestamps automatically
    public override async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        foreach (var entry in ChangeTracker.Entries<BaseEntity>())
        {
            switch (entry.State)
            {
                case EntityState.Added:
                    // BaseEntity already stamps "now" on construction; an explicitly supplied date (legacy history, imports) is kept.
                    if (entry.Entity.CreatedAt == default) entry.Entity.CreatedAt = DateTime.UtcNow;
                    break;
                case EntityState.Modified:
                    entry.Entity.UpdatedAt = DateTime.UtcNow;
                    break;
            }
        }

        EnforceAppendOnlyLedger();
        return await base.SaveChangesAsync(cancellationToken);
    }

    public override int SaveChanges()
    {
        foreach (var entry in ChangeTracker.Entries<BaseEntity>())
        {
            switch (entry.State)
            {
                case EntityState.Added:
                    // BaseEntity already stamps "now" on construction; an explicitly supplied date (legacy history, imports) is kept.
                    if (entry.Entity.CreatedAt == default) entry.Entity.CreatedAt = DateTime.UtcNow;
                    break;
                case EntityState.Modified:
                    entry.Entity.UpdatedAt = DateTime.UtcNow;
                    break;
            }
        }

        EnforceAppendOnlyLedger();
        return base.SaveChanges();
    }

    /// <summary>PaymentLedgerEntry rows are append-only: any update or delete is refused.</summary>
    private void EnforceAppendOnlyLedger()
    {
        if (ChangeTracker.Entries<PaymentLedgerEntry>().Any(e => e.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Payment ledger entries are append-only and cannot be modified or deleted.");

        if (!AllowLeadActivityRewrite && ChangeTracker.Entries<LeadActivity>().Any(e => e.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("Lead activities are append-only and cannot be modified or deleted.");

        if (!AllowAiRunPromptScrub && ChangeTracker.Entries<AiRun>().Any(e => e.State is EntityState.Modified or EntityState.Deleted))
            throw new InvalidOperationException("AI run log entries are append-only and cannot be modified or deleted.");
    }

    // Real Estate
    public DbSet<Property> Properties => Set<Property>();
    public DbSet<PropertyType> PropertyTypes => Set<PropertyType>();
    public DbSet<PropertyCategory> PropertyCategories => Set<PropertyCategory>();
    public DbSet<PropertyMainType> PropertyMainTypes => Set<PropertyMainType>();
    public DbSet<PropertyImage> PropertyImages => Set<PropertyImage>();
    public DbSet<Agent> Agents => Set<Agent>();
    public DbSet<Project> Projects => Set<Project>();
    public DbSet<Consult> Consults => Set<Consult>();

    // Blog
    public DbSet<Blog> Blogs => Set<Blog>();
    public DbSet<BlogCategory> BlogCategories => Set<BlogCategory>();
    public DbSet<BlogTag> BlogTags => Set<BlogTag>();
    public DbSet<BlogPostTag> BlogPostTags => Set<BlogPostTag>();

    // Pages
    public DbSet<Page> Pages => Set<Page>();

    // FAQs
    public DbSet<FAQ> FAQs => Set<FAQ>();
    public DbSet<FAQCategory> FAQCategories => Set<FAQCategory>();

    // Careers
    public DbSet<Career> Careers => Set<Career>();
    public DbSet<JobApplication> JobApplications => Set<JobApplication>();

    // Locations
    public DbSet<Country> Countries => Set<Country>();
    public DbSet<State> States => Set<State>();
    public DbSet<City> Cities => Set<City>();

    // Media
    public DbSet<MediaFile> MediaFiles => Set<MediaFile>();
    public DbSet<MediaFolder> MediaFolders => Set<MediaFolder>();

    // Other
    public DbSet<Testimonial> Testimonials => Set<Testimonial>();
    public DbSet<Contact> Contacts => Set<Contact>();
    public DbSet<ContactReply> ContactReplies => Set<ContactReply>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<Setting> Settings => Set<Setting>();
    public DbSet<FavoriteProperty> FavoriteProperties => Set<FavoriteProperty>();
    public DbSet<NewsletterSubscriber> NewsletterSubscribers => Set<NewsletterSubscriber>();
    public DbSet<AgentApplication> AgentApplications => Set<AgentApplication>();
    public DbSet<UserNotification> UserNotifications => Set<UserNotification>();
    public DbSet<Message> Messages => Set<Message>();

    // Marketing
    public DbSet<EmailTemplate> EmailTemplates => Set<EmailTemplate>();
    public DbSet<Campaign> Campaigns => Set<Campaign>();
    public DbSet<Promotion> Promotions => Set<Promotion>();

    // Featured Content
    public DbSet<FeaturedArea> FeaturedAreas => Set<FeaturedArea>();

    // ---- Foundation / module entities (configured in Data/Configurations/ModuleEntityConfigurations.cs) ----
    public DbSet<ServiceCategory> ServiceCategories => Set<ServiceCategory>();
    public DbSet<ServiceItem> ServiceItems => Set<ServiceItem>();
    public DbSet<ServiceRequest> ServiceRequests => Set<ServiceRequest>();
    public DbSet<TeamGroup> TeamGroups => Set<TeamGroup>();
    public DbSet<TeamMember> TeamMembers => Set<TeamMember>();
    public DbSet<MenuItem> MenuItems => Set<MenuItem>();
    public DbSet<Booking> Bookings => Set<Booking>();
    public DbSet<InstallmentPlan> InstallmentPlans => Set<InstallmentPlan>();
    public DbSet<Installment> Installments => Set<Installment>();
    public DbSet<Lease> Leases => Set<Lease>();
    public DbSet<RentInvoice> RentInvoices => Set<RentInvoice>();
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<PaymentLedgerEntry> PaymentLedgerEntries => Set<PaymentLedgerEntry>();
    public DbSet<PaymentRefund> PaymentRefunds => Set<PaymentRefund>();
    public DbSet<BankTransferRecord> BankTransferRecords => Set<BankTransferRecord>();

    // ---- Leads (CRM) + AI (configured in Data/Configurations/LeadEntityConfigurations.cs) ----
    public DbSet<Lead> Leads => Set<Lead>();
    public DbSet<LeadStage> LeadStages => Set<LeadStage>();
    public DbSet<LeadSource> LeadSources => Set<LeadSource>();
    public DbSet<LeadLostReason> LeadLostReasons => Set<LeadLostReason>();
    public DbSet<LeadTag> LeadTags => Set<LeadTag>();
    public DbSet<LeadTagMap> LeadTagMaps => Set<LeadTagMap>();
    public DbSet<LeadTeam> LeadTeams => Set<LeadTeam>();
    public DbSet<LeadTeamMember> LeadTeamMembers => Set<LeadTeamMember>();
    public DbSet<LeadActivity> LeadActivities => Set<LeadActivity>();
    public DbSet<LeadTask> LeadTasks => Set<LeadTask>();
    public DbSet<LeadAssignmentRule> LeadAssignmentRules => Set<LeadAssignmentRule>();
    public DbSet<LeadAssignmentPoolMember> LeadAssignmentPoolMembers => Set<LeadAssignmentPoolMember>();
    public DbSet<LeadScoreRule> LeadScoreRules => Set<LeadScoreRule>();
    public DbSet<LeadDocument> LeadDocuments => Set<LeadDocument>();
    public DbSet<LeadConsent> LeadConsents => Set<LeadConsent>();
    public DbSet<LeadSourceHistory> LeadSourceHistories => Set<LeadSourceHistory>();
    public DbSet<LeadSavedView> LeadSavedViews => Set<LeadSavedView>();
    public DbSet<AiRun> AiRuns => Set<AiRun>();
    public DbSet<AiUsage> AiUsages => Set<AiUsage>();

    /// <summary>Set to true ONLY by the lead anonymization service to scrub personal data in timeline rows.</summary>
    public bool AllowLeadActivityRewrite { get; set; }

    /// <summary>Set only by the lead anonymization (right to erasure): lets it blank PromptText / ResponseText of AiRun rows.</summary>
    public bool AllowAiRunPromptScrub { get; set; }
    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        // Identity sizes these composite-key columns from IdentityOptions.Stores.MaxLengthForKeys, which the web host
        // sets to 128 (default UI) but a bare context sees as 450. Pin 128 so the schema never depends on the host
        // (the migrations were created with 128).
        builder.Entity<IdentityUserLogin<string>>(b =>
        {
            b.Property(l => l.LoginProvider).HasMaxLength(128);
            b.Property(l => l.ProviderKey).HasMaxLength(128);
        });
        builder.Entity<IdentityUserToken<string>>(b =>
        {
            b.Property(t => t.LoginProvider).HasMaxLength(128);
            b.Property(t => t.Name).HasMaxLength(128);
        });

        // Apply global query filters for soft delete on all entities inheriting from BaseEntity
        builder.Entity<Property>().HasQueryFilter(e => !e.IsDeleted);
        builder.Entity<PropertyType>().HasQueryFilter(e => !e.IsDeleted);
        builder.Entity<PropertyCategory>().HasQueryFilter(e => !e.IsDeleted);
        builder.Entity<PropertyMainType>().HasQueryFilter(e => !e.IsDeleted);
        builder.Entity<PropertyImage>().HasQueryFilter(e => !e.IsDeleted);
        builder.Entity<Agent>().HasQueryFilter(e => !e.IsDeleted);
        builder.Entity<Blog>().HasQueryFilter(e => !e.IsDeleted);
        builder.Entity<BlogCategory>().HasQueryFilter(e => !e.IsDeleted);
        builder.Entity<BlogTag>().HasQueryFilter(e => !e.IsDeleted);
        builder.Entity<Page>().HasQueryFilter(e => !e.IsDeleted);
        builder.Entity<Project>().HasQueryFilter(e => !e.IsDeleted);
        builder.Entity<Testimonial>().HasQueryFilter(e => !e.IsDeleted);
        builder.Entity<Contact>().HasQueryFilter(e => !e.IsDeleted);
        builder.Entity<FavoriteProperty>().HasQueryFilter(e => !e.IsDeleted);
        builder.Entity<NewsletterSubscriber>().HasQueryFilter(e => !e.IsDeleted);
        builder.Entity<AgentApplication>().HasQueryFilter(e => !e.IsDeleted);
        builder.Entity<UserNotification>().HasQueryFilter(e => !e.IsDeleted);
        builder.Entity<Career>().HasQueryFilter(e => !e.IsDeleted);
        builder.Entity<JobApplication>().HasQueryFilter(e => !e.IsDeleted);
        builder.Entity<Consult>().HasQueryFilter(e => !e.IsDeleted);
        builder.Entity<FAQ>().HasQueryFilter(e => !e.IsDeleted);
        builder.Entity<FAQCategory>().HasQueryFilter(e => !e.IsDeleted);
        builder.Entity<Country>().HasQueryFilter(e => !e.IsDeleted);
        builder.Entity<State>().HasQueryFilter(e => !e.IsDeleted);
        builder.Entity<City>().HasQueryFilter(e => !e.IsDeleted);
        builder.Entity<MediaFile>().HasQueryFilter(e => !e.IsDeleted);
        builder.Entity<MediaFolder>().HasQueryFilter(e => !e.IsDeleted);
        builder.Entity<Message>().HasQueryFilter(e => !e.IsDeleted);
        builder.Entity<EmailTemplate>().HasQueryFilter(e => !e.IsDeleted);
        builder.Entity<Campaign>().HasQueryFilter(e => !e.IsDeleted);
        builder.Entity<Promotion>().HasQueryFilter(e => !e.IsDeleted);
        builder.Entity<FeaturedArea>().HasQueryFilter(e => !e.IsDeleted);

        // Property
        builder.Entity<Property>(entity =>
        {
            entity.HasIndex(e => e.Slug).IsUnique();
            entity.Property(e => e.Price).HasPrecision(18, 2);
            entity.Property(e => e.RentAmount).HasPrecision(18, 2);
            entity.Property(e => e.Area).HasPrecision(18, 2);

            // Indexes for frequently filtered columns
            entity.HasIndex(e => e.IsActive);
            entity.HasIndex(e => e.IsFeatured);
            entity.HasIndex(e => e.Status);
            entity.HasIndex(e => e.AgentId);
            entity.HasIndex(e => e.City);

            // ---- Read-performance indexes --------------------------------------------------
            // Every public query starts with the soft-delete filter (IsDeleted = 0) and IsActive,
            // then sorts by IsFeatured/CreatedAt or Price. Filtered composite indexes let SQL
            // Server answer the listing, home page and "similar properties" queries from a small
            // ordered index instead of scanning and sorting the whole table on every request.
            entity.HasIndex(e => new { e.IsActive, e.IsFeatured, e.CreatedAt })
                .HasDatabaseName("IX_Properties_Active_Featured_CreatedAt")
                .HasFilter("[IsDeleted] = 0");

            entity.HasIndex(e => new { e.IsActive, e.Price })
                .HasDatabaseName("IX_Properties_Active_Price")
                .HasFilter("[IsDeleted] = 0");

            entity.HasIndex(e => new { e.IsActive, e.PropertyTypeId, e.CreatedAt })
                .HasDatabaseName("IX_Properties_Active_Type_CreatedAt")
                .HasFilter("[IsDeleted] = 0");

            entity.HasIndex(e => new { e.IsActive, e.PropertyCategoryId, e.CreatedAt })
                .HasDatabaseName("IX_Properties_Active_Category_CreatedAt")
                .HasFilter("[IsDeleted] = 0");

            entity.HasIndex(e => new { e.AgentId, e.IsActive, e.CreatedAt })
                .HasDatabaseName("IX_Properties_Agent_Active_CreatedAt")
                .HasFilter("[IsDeleted] = 0");

            // Only ever one row each; a tiny filtered index makes the home-page lookups free.
            entity.HasIndex(e => e.IsPremiumListing)
                .HasDatabaseName("IX_Properties_PremiumListing")
                .HasFilter("[IsPremiumListing] = 1 AND [IsDeleted] = 0");

            entity.HasIndex(e => e.IsPrimeLocation)
                .HasDatabaseName("IX_Properties_PrimeLocation")
                .HasFilter("[IsPrimeLocation] = 1 AND [IsDeleted] = 0");

            entity.HasOne(e => e.PropertyType)
                .WithMany(t => t.Properties)
                .HasForeignKey(e => e.PropertyTypeId)
                .OnDelete(DeleteBehavior.NoAction);

            entity.HasOne(e => e.PropertyCategory)
                .WithMany(c => c.Properties)
                .HasForeignKey(e => e.PropertyCategoryId)
                .OnDelete(DeleteBehavior.NoAction);

            entity.HasOne(e => e.Agent)
                .WithMany(a => a.Properties)
                .HasForeignKey(e => e.AgentId)
                .OnDelete(DeleteBehavior.NoAction);

            entity.HasOne<ApplicationUser>()
                .WithMany()
                .HasForeignKey(e => e.CreatedByUserId)
                .OnDelete(DeleteBehavior.NoAction);
        });

        // PropertyType
        builder.Entity<PropertyType>(entity =>
        {
            entity.HasIndex(e => e.Slug).IsUnique();

            entity.HasOne(e => e.PropertyMainType)
                .WithMany(m => m.SubTypes)
                .HasForeignKey(e => e.PropertyMainTypeId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        // PropertyCategory
        builder.Entity<PropertyCategory>(entity =>
        {
            entity.HasIndex(e => e.Slug).IsUnique();
        });

        // PropertyMainType
        builder.Entity<PropertyMainType>(entity =>
        {
            entity.HasIndex(e => e.Slug).IsUnique();
        });

        // PropertyImage
        builder.Entity<PropertyImage>(entity =>
        {
            // Unfiltered on purpose: it replaces the plain PropertyId FK index, so it must also
            // serve lookups that ignore the soft-delete filter (cascades, admin restore).
            entity.HasIndex(e => new { e.PropertyId, e.SortOrder })
                .HasDatabaseName("IX_PropertyImages_Property_SortOrder");

            entity.HasOne(e => e.Property)
                .WithMany(p => p.Images)
                .HasForeignKey(e => e.PropertyId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // Agent
        builder.Entity<Agent>(entity =>
        {
            entity.HasIndex(e => e.Slug).IsUnique();

            // Public agent lists filter on IsActive/IsFeatured; agent/user dashboards look an
            // agent up by e-mail on every request.
            // (Email is nvarchar(max) and cannot be indexed without narrowing the column.)
            entity.HasIndex(e => new { e.IsActive, e.IsFeatured, e.Name })
                .HasDatabaseName("IX_Agents_Active_Featured_Name")
                .HasFilter("[IsDeleted] = 0");
        });

        // Blog
        builder.Entity<Blog>(entity =>
        {
            entity.HasIndex(e => e.Slug).IsUnique();
            entity.HasIndex(e => e.IsPublished);

            // Blog index / latest posts: WHERE IsPublished = 1 ORDER BY PublishedAt DESC
            entity.HasIndex(e => new { e.IsPublished, e.PublishedAt, e.CreatedAt })
                .HasDatabaseName("IX_Blogs_Published_PublishedAt")
                .HasFilter("[IsDeleted] = 0");
            // Unfiltered on purpose: it replaces the plain BlogCategoryId FK index.
            entity.HasIndex(e => new { e.BlogCategoryId, e.IsPublished, e.PublishedAt })
                .HasDatabaseName("IX_Blogs_Category_Published_PublishedAt");

            entity.HasOne(e => e.BlogCategory)
                .WithMany(c => c.Blogs)
                .HasForeignKey(e => e.BlogCategoryId)
                .OnDelete(DeleteBehavior.NoAction);

            entity.HasOne<ApplicationUser>()
                .WithMany()
                .HasForeignKey(e => e.UserId)
                .OnDelete(DeleteBehavior.NoAction);
        });

        // BlogCategory
        builder.Entity<BlogCategory>(entity =>
        {
            entity.HasIndex(e => e.Slug).IsUnique();
        });

        // Page
        builder.Entity<Page>(entity =>
        {
            entity.HasIndex(e => e.Slug).IsUnique();
            entity.HasIndex(e => e.IsActive)
                .HasDatabaseName("IX_Pages_Active")
                .HasFilter("[IsDeleted] = 0");
        });

        // Project
        builder.Entity<Project>(entity =>
        {
            entity.HasIndex(e => e.Slug).IsUnique();
            entity.HasIndex(e => new { e.IsActive, e.IsFeatured, e.CreatedAt })
                .HasDatabaseName("IX_Projects_Active_Featured_CreatedAt")
                .HasFilter("[IsDeleted] = 0");
        });

        // Setting
        builder.Entity<Setting>(entity =>
        {
            entity.HasIndex(e => e.Key).IsUnique();
        });

        // FavoriteProperty
        builder.Entity<FavoriteProperty>(entity =>
        {
            entity.HasIndex(e => new { e.UserId, e.PropertyId }).IsUnique();

            entity.HasOne(e => e.Property)
                .WithMany()
                .HasForeignKey(e => e.PropertyId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne<ApplicationUser>()
                .WithMany()
                .HasForeignKey(e => e.UserId)
                .OnDelete(DeleteBehavior.NoAction);
        });

        // NewsletterSubscriber
        builder.Entity<NewsletterSubscriber>(entity =>
        {
            entity.HasIndex(e => e.Email).IsUnique();
        });

        // AgentApplication
        builder.Entity<AgentApplication>(entity =>
        {
            entity.HasIndex(e => e.UserId);
            entity.HasIndex(e => e.Status);
        });

        // UserNotification
        builder.Entity<UserNotification>(entity =>
        {
            entity.HasIndex(e => e.UserId);
            entity.HasIndex(e => new { e.UserId, e.IsRead });

            entity.HasOne<ApplicationUser>()
                .WithMany()
                .HasForeignKey(e => e.UserId)
                .OnDelete(DeleteBehavior.NoAction);
        });

        // Career
        builder.Entity<Career>(entity =>
        {
            entity.HasIndex(e => e.Name);
            entity.HasIndex(e => e.IsActive);
        });

        // Testimonial: public carousel = WHERE IsActive ORDER BY CreatedAt DESC
        builder.Entity<Testimonial>(entity =>
        {
            entity.HasIndex(e => new { e.IsActive, e.CreatedAt })
                .HasDatabaseName("IX_Testimonials_Active_CreatedAt")
                .HasFilter("[IsDeleted] = 0");
        });

        // Newsletter: active-subscriber list for campaigns
        builder.Entity<NewsletterSubscriber>(entity =>
        {
            entity.HasIndex(e => e.IsActive)
                .HasDatabaseName("IX_NewsletterSubscribers_Active")
                .HasFilter("[IsDeleted] = 0");
        });

        // JobApplication: admin list is per career and newest first. (Email/Status are
        // nvarchar(max) and cannot be indexed without narrowing the columns.)
        builder.Entity<JobApplication>(entity =>
        {
            entity.HasIndex(e => new { e.CareerId, e.CreatedAt })
                .HasDatabaseName("IX_JobApplications_Career_CreatedAt");
        });

        // Consult: admin inbox sorted newest first
        builder.Entity<Consult>(entity =>
        {
            entity.HasIndex(e => e.CreatedAt)
                .HasDatabaseName("IX_Consults_CreatedAt")
                .HasFilter("[IsDeleted] = 0");
        });

        // Consult
        builder.Entity<Consult>(entity =>
        {
            entity.HasOne(e => e.Property)
                .WithMany()
                .HasForeignKey(e => e.PropertyId)
                .OnDelete(DeleteBehavior.NoAction);

            entity.HasOne(e => e.Project)
                .WithMany()
                .HasForeignKey(e => e.ProjectId)
                .OnDelete(DeleteBehavior.NoAction);
        });

        // FAQ
        builder.Entity<FAQ>(entity =>
        {
            entity.HasIndex(e => new { e.IsActive, e.CategoryId, e.Order })
                .HasDatabaseName("IX_FAQs_Active_Category_Order")
                .HasFilter("[IsDeleted] = 0");

            entity.HasOne(e => e.Category)
                .WithMany(c => c.FAQs)
                .HasForeignKey(e => e.CategoryId)
                .OnDelete(DeleteBehavior.NoAction);
        });

        // FAQCategory
        builder.Entity<FAQCategory>(entity =>
        {
            entity.HasIndex(e => e.Name);
        });

        // BlogTag
        builder.Entity<BlogTag>(entity =>
        {
            entity.HasIndex(e => e.Slug).IsUnique();
        });

        // BlogPostTag (Many-to-Many join table)
        builder.Entity<BlogPostTag>(entity =>
        {
            entity.HasKey(e => new { e.BlogId, e.TagId });
            entity.HasQueryFilter(e => !e.Blog!.IsDeleted);

            entity.HasOne(e => e.Blog)
                .WithMany(b => b.BlogPostTags)
                .HasForeignKey(e => e.BlogId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(e => e.Tag)
                .WithMany(t => t.BlogPostTags)
                .HasForeignKey(e => e.TagId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // Country
        builder.Entity<Country>(entity =>
        {
            entity.HasIndex(e => e.Code).IsUnique();
        });

        // State
        builder.Entity<State>(entity =>
        {
            entity.HasIndex(e => e.Slug);

            entity.HasOne(e => e.Country)
                .WithMany(c => c.States)
                .HasForeignKey(e => e.CountryId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // City
        builder.Entity<City>(entity =>
        {
            entity.HasIndex(e => e.Slug);

            entity.HasOne(e => e.State)
                .WithMany(s => s.Cities)
                .HasForeignKey(e => e.StateId)
                .OnDelete(DeleteBehavior.NoAction);

            entity.HasOne(e => e.Country)
                .WithMany(c => c.Cities)
                .HasForeignKey(e => e.CountryId)
                .OnDelete(DeleteBehavior.NoAction);
        });

        // MediaFolder
        builder.Entity<MediaFolder>(entity =>
        {
            entity.HasIndex(e => e.Slug);

            entity.HasOne(e => e.Parent)
                .WithMany(f => f.Children)
                .HasForeignKey(e => e.ParentId)
                .OnDelete(DeleteBehavior.NoAction);
        });

        // MediaFile
        builder.Entity<MediaFile>(entity =>
        {
            entity.HasOne(e => e.Folder)
                .WithMany(f => f.Files)
                .HasForeignKey(e => e.FolderId)
                .OnDelete(DeleteBehavior.NoAction);
        });

        // Message
        builder.Entity<Message>(entity =>
        {
            entity.HasIndex(e => e.SenderId);
            entity.HasIndex(e => e.ReceiverId);
            entity.HasIndex(e => e.ConversationId);

            entity.HasOne(e => e.ParentMessage)
                .WithMany(m => m.Replies)
                .HasForeignKey(e => e.ParentMessageId)
                .OnDelete(DeleteBehavior.NoAction);

            entity.HasOne(e => e.Property)
                .WithMany()
                .HasForeignKey(e => e.PropertyId)
                .OnDelete(DeleteBehavior.NoAction);

            entity.HasOne<ApplicationUser>()
                .WithMany()
                .HasForeignKey(e => e.SenderId)
                .OnDelete(DeleteBehavior.NoAction);

            entity.HasOne<ApplicationUser>()
                .WithMany()
                .HasForeignKey(e => e.ReceiverId)
                .OnDelete(DeleteBehavior.NoAction);
        });

        // Promotion
        builder.Entity<Promotion>(entity =>
        {
            entity.Property(e => e.DiscountValue).HasPrecision(18, 2);
        });

        // FeaturedArea
        builder.Entity<FeaturedArea>(entity =>
        {
            entity.HasIndex(e => e.Slug).IsUnique();
            entity.HasIndex(e => e.DisplayOrder);
        });

        // Contact
        builder.Entity<Contact>(entity =>
        {
            entity.HasIndex(e => e.IsRead);
            entity.HasIndex(e => e.CreatedAt);

            entity.HasOne(e => e.Property)
                .WithMany()
                .HasForeignKey(e => e.PropertyId)
                .OnDelete(DeleteBehavior.NoAction);

            entity.HasOne(e => e.Agent)
                .WithMany()
                .HasForeignKey(e => e.AgentId)
                .OnDelete(DeleteBehavior.NoAction);
        });

        // ContactReply - the email thread of a contact message
        builder.Entity<ContactReply>(entity =>
        {
            entity.HasQueryFilter(e => !e.IsDeleted);
            entity.HasIndex(e => new { e.ContactId, e.MessageDate });
            entity.HasIndex(e => e.EmailMessageId).IsUnique().HasFilter("[EmailMessageId] IS NOT NULL");

            entity.HasOne(e => e.Contact)
                .WithMany(c => c.Replies)
                .HasForeignKey(e => e.ContactId)
                .OnDelete(DeleteBehavior.NoAction);
        });

        // AuditLog - insert-only (UPDATE/DELETE are also blocked by a database trigger)
        builder.Entity<AuditLog>(entity =>
        {
            entity.HasIndex(e => e.Timestamp);
            entity.HasIndex(e => new { e.EntityType, e.EntityId });
            entity.HasIndex(e => e.UserId);
            entity.HasIndex(e => e.Action);
        });
        // Module entities (ServiceCategory, Payment, Booking, ...). Module agents never edit this file.
        builder.ApplyConfigurationsFromAssembly(typeof(ApplicationDbContext).Assembly);
    }
}

public class ApplicationUser : IdentityUser
{
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public string? ProfilePhoto { get; set; }
    public DateTime? CreatedAt { get; set; } = DateTime.UtcNow;

    // Additional registration fields
    public string? Address { get; set; }
    public string? City { get; set; }
    public string? State { get; set; }
    public string? ZipCode { get; set; }
    public string? Country { get; set; }
    public DateTime? DateOfBirth { get; set; }
    public string? Gender { get; set; }
    public string? NationalId { get; set; }

    // Agent related
    public int? AgentProfileId { get; set; } // Links to Agent entity if user is an agent

    // Account status (soft delete for users)
    public bool IsActive { get; set; } = true;
    public DateTime? DeactivatedAt { get; set; }
    public string? DeactivatedReason { get; set; }
    public string? DeactivatedBy { get; set; }
}
