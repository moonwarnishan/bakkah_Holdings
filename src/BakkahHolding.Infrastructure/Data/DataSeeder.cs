using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Entities;

namespace BakkahHolding.Infrastructure.Data;

public static partial class DataSeeder
{
    /// <summary>
    /// Applies pending EF Core migrations and seeds reference data.
    /// Called from a background hosted service after the web host has started - never
    /// inline during start-up - so a slow or unreachable database cannot stop the site.
    /// </summary>
    /// <param name="serviceProvider">A scoped or root provider; a new scope is created internally.</param>
    /// <param name="runMigrations">Apply pending migrations first.</param>
    /// <param name="runSeeding">Insert missing seed data.</param>
    public static async Task SeedDataAsync(IServiceProvider serviceProvider, bool runMigrations = true, bool runSeeding = true)
    {
        using var scope = serviceProvider.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var configuration = scope.ServiceProvider.GetRequiredService<Microsoft.Extensions.Configuration.IConfiguration>();

        // Ensure database is created and migrated
        if (runMigrations)
        {
            await context.Database.MigrateAsync();
        }

        if (!runSeeding)
        {
            return;
        }

        // Production seed: roles + permissions, super admin, lookups, default settings, menus, legal pages.
        // Idempotent: safe to run on every start-up; it only inserts what is missing.
        await ProductionSeedAsync(scope.ServiceProvider, context, configuration);

        // Demo seed (sample properties, team, services) only when explicitly enabled (development).
        if (bool.TryParse(configuration["Seed:Demo"], out var seedDemo) && seedDemo)
        {
            await DemoSeedAsync(scope.ServiceProvider, context);
        }
    }

    /// <summary>Lookups and legal pages that existed before the foundation work. Kept as is.</summary>
    private static async Task SeedLookupsAndPagesAsync(ApplicationDbContext context)
    {
        if (!await context.PropertyTypes.IgnoreQueryFilters().AnyAsync())
        {
            await SeedPropertyTypesAsync(context);
        }

        if (!await context.PropertyCategories.IgnoreQueryFilters().AnyAsync())
        {
            await SeedPropertyCategoriesAsync(context);
        }

        // Always check for missing property main types / sub types (merge, never duplicates)
        await SeedPropertyMainTypesAndSubTypesAsync(context);
        await LookupBanglaNames.FillAsync(context);

        // Always check for missing pages
        await SeedPagesAsync(context);
    }

    private static async Task SeedPropertyTypesAsync(ApplicationDbContext context)
    {
        var types = new List<PropertyType>
        {
            new() { Name = "Apartment", Slug = "apartment", Icon = "bi-building", IsActive = true },
            new() { Name = "House", Slug = "house", Icon = "bi-house-door", IsActive = true },
            new() { Name = "Villa", Slug = "villa", Icon = "bi-house", IsActive = true },
            new() { Name = "Penthouse", Slug = "penthouse", Icon = "bi-building", IsActive = true },
            new() { Name = "Commercial", Slug = "commercial", Icon = "bi-shop", IsActive = true },
            new() { Name = "Land", Slug = "land", Icon = "bi-geo-alt", IsActive = true },
            new() { Name = "Office", Slug = "office", Icon = "bi-buildings", IsActive = true },
            new() { Name = "Townhouse", Slug = "townhouse", Icon = "bi-house-heart", IsActive = true }
        };

        await context.PropertyTypes.AddRangeAsync(types);
        await context.SaveChangesAsync();
    }

    private static async Task SeedPropertyCategoriesAsync(ApplicationDbContext context)
    {
        var categories = new List<PropertyCategory>
        {
            new() { Name = "For Sale", Slug = "for-sale", IsActive = true },
            new() { Name = "For Rent", Slug = "for-rent", IsActive = true },
            new() { Name = "New Development", Slug = "new-development", IsActive = true },
            new() { Name = "Foreclosure", Slug = "foreclosure", IsActive = true }
        };

        await context.PropertyCategories.AddRangeAsync(categories);
        await context.SaveChangesAsync();
    }

    private static string Slugify(string name) => name.ToLowerInvariant().Replace(" ", "-");

    /// <summary>
    /// Merge-seeds the Residential/Commercial/Land/... property main types and their sub types.
    /// Runs on every startup. Never touches or duplicates existing rows - only inserts what is
    /// missing (matched by slug) and links pre-existing sub types to their group when unset.
    /// </summary>
    private static async Task SeedPropertyMainTypesAndSubTypesAsync(ApplicationDbContext context)
    {
        var mainTypeDefs = new (string Name, int SortOrder)[]
        {
            ("Residential", 1),
            ("Commercial", 2),
            ("Industrial", 3),
            ("Land", 4),
            ("Agriculture", 5),
            ("Hospitality", 6),
            ("Special Properties", 7),
            ("Investment", 8),
        };

        var existingMainTypes = await context.PropertyMainTypes.IgnoreQueryFilters()
            .Where(m => m.Slug != null)
            .ToDictionaryAsync(m => m.Slug!, m => m);

        foreach (var (name, sortOrder) in mainTypeDefs)
        {
            var slug = Slugify(name);
            if (!existingMainTypes.ContainsKey(slug))
            {
                var mainType = new PropertyMainType { Name = name, Slug = slug, SortOrder = sortOrder, IsActive = true };
                context.PropertyMainTypes.Add(mainType);
                existingMainTypes[slug] = mainType;
            }
        }

        await context.SaveChangesAsync();

        // Sub types grouped under each main type, exactly as requested.
        var subTypesByGroup = new Dictionary<string, string[]>
        {
            ["Residential"] = new[] { "Apartment", "House", "Villa", "Duplex", "Penthouse", "Plot", "Serviced Apartment" },
            ["Commercial"] = new[] { "Office", "Shop", "Showroom", "Restaurant", "Hotel", "Medical Space", "Co-working" },
            ["Industrial"] = new[] { "Factory", "Warehouse", "Industrial Land" },
            ["Land"] = new[] { "Residential Plot", "Commercial Plot", "Agricultural Land", "Industrial Plot", "Development Land" },
            ["Agriculture"] = new[] { "Farm", "Fishery", "Orchard", "Poultry", "Dairy" },
            ["Hospitality"] = new[] { "Resort", "Holiday Home", "Homestay" },
            ["Special Properties"] = new[] { "Petrol Pump", "Hospital", "School", "Community Centre", "Sports Complex" },
            ["Investment"] = new[] { "Ready", "Under Construction", "Off-Plan", "Rental Investment", "Auction", "Joint Venture" },
        };

        // Legacy sub types that already existed before this hierarchy was introduced.
        // They are kept as-is (properties referencing them are unaffected) and simply
        // assigned to the most sensible group if not already grouped.
        var legacyGroupBySlug = new Dictionary<string, string>
        {
            ["commercial"] = "Commercial",
            ["land"] = "Land",
            ["townhouse"] = "Residential",
        };

        var existingSubTypes = await context.PropertyTypes.IgnoreQueryFilters()
            .Where(t => t.Slug != null)
            .ToDictionaryAsync(t => t.Slug!, t => t);

        foreach (var (groupName, subTypeNames) in subTypesByGroup)
        {
            var mainType = existingMainTypes[Slugify(groupName)];

            foreach (var subTypeName in subTypeNames)
            {
                var slug = Slugify(subTypeName);

                if (existingSubTypes.TryGetValue(slug, out var existing))
                {
                    // Already present (e.g. legacy Apartment/House/Villa/Penthouse/Office) - link, don't duplicate.
                    if (existing.PropertyMainTypeId == null)
                    {
                        existing.PropertyMainTypeId = mainType.Id;
                    }
                }
                else
                {
                    var newSubType = new PropertyType
                    {
                        Name = subTypeName,
                        Slug = slug,
                        IsActive = true,
                        PropertyMainTypeId = mainType.Id
                    };
                    context.PropertyTypes.Add(newSubType);
                    existingSubTypes[slug] = newSubType;
                }
            }
        }

        // Link any remaining legacy sub types that aren't part of the master list above.
        foreach (var (slug, groupName) in legacyGroupBySlug)
        {
            if (existingSubTypes.TryGetValue(slug, out var legacy) && legacy.PropertyMainTypeId == null)
            {
                legacy.PropertyMainTypeId = existingMainTypes[Slugify(groupName)].Id;
            }
        }

        await context.SaveChangesAsync();
    }

    private static List<string> GetPropertyImages(int typeId, int villaId, int houseId, int apartmentId)
    {
        if (typeId == villaId)
        {
            return new List<string>
            {
                "/images/properties/1.jpg",
                "/images/properties/2.jpg",
                "/images/properties/3.jpg",
                "/images/properties/4.jpg"
            };
        }
        if (typeId == houseId)
        {
            return new List<string>
            {
                "/images/properties/5.jpg",
                "/images/properties/6.jpg",
                "/images/properties/7.jpg",
                "/images/properties/8.jpg"
            };
        }
        // Default apartment/other images
        return new List<string>
        {
            "/images/properties/9.jpg",
            "/images/properties/10.jpg",
            "/images/properties/11.jpg",
            "/images/properties/12.jpg"
        };
    }

    private static async Task SeedPagesAsync(ApplicationDbContext context)
    {
        var pages = new List<Page>
        {
            new()
            {
                Title = "About Us",
                Slug = "about",
                Content = @"<h2>Welcome to Bakkah Holding Ltd</h2>
<p>Bakkah Holding Ltd is a premier real estate company dedicated to helping you find your dream home. With years of experience in the industry, we have built a reputation for excellence, integrity, and personalized service.</p>

<h3>Our Mission</h3>
<p>Our mission is to provide exceptional real estate services that exceed our clients' expectations. We believe in building lasting relationships based on trust, transparency, and a deep understanding of our clients' needs.</p>

<h3>Why Choose Us?</h3>
<ul>
<li><strong>Expert Team:</strong> Our agents are highly trained professionals with extensive knowledge of the local market.</li>
<li><strong>Personalized Service:</strong> We take the time to understand your unique requirements and preferences.</li>
<li><strong>Wide Selection:</strong> Access to an extensive portfolio of properties to suit every budget and lifestyle.</li>
<li><strong>Transparent Process:</strong> Clear communication and honest advice throughout your real estate journey.</li>
</ul>

<h3>Our Values</h3>
<p>At Bakkah Holding Ltd, we are guided by our core values of integrity, professionalism, and customer satisfaction. We strive to make every transaction smooth and stress-free for our clients.</p>",
                Description = "Learn about Bakkah Holding Ltd and our commitment to excellence in real estate.",
                MetaTitle = "About Us - Bakkah Holding Ltd",
                MetaDescription = "Discover Bakkah Holding Ltd, your trusted partner in finding the perfect home. Learn about our mission, values, and expert team.",
                IsActive = true
            },
            new()
            {
                Title = "Terms of Service",
                Slug = "terms-of-services",
                Content = @"<h2>Terms of Service</h2>
<p>Last updated: January 2024</p>

<h3>1. Agreement to Terms</h3>
<p>By accessing and using Bakkah Holding Ltd' website and services, you agree to be bound by these Terms of Service. If you do not agree to these terms, please do not use our services.</p>

<h3>2. Use of Services</h3>
<p>Our services are provided for informational purposes related to real estate listings and services. You agree to use our services only for lawful purposes and in accordance with these terms.</p>

<h3>3. Property Listings</h3>
<p>While we strive to provide accurate and up-to-date information, we make no warranties about the completeness, reliability, or accuracy of property listings. All property information should be verified independently.</p>

<h3>4. User Accounts</h3>
<p>If you create an account with us, you are responsible for maintaining the confidentiality of your account information and for all activities that occur under your account.</p>

<h3>5. Intellectual Property</h3>
<p>All content on this website, including text, images, logos, and graphics, is the property of Bakkah Holding Ltd and is protected by copyright and other intellectual property laws.</p>

<h3>6. Limitation of Liability</h3>
<p>Bakkah Holding Ltd shall not be liable for any indirect, incidental, special, or consequential damages arising out of or in connection with your use of our services.</p>

<h3>7. Changes to Terms</h3>
<p>We reserve the right to modify these terms at any time. Continued use of our services after changes constitutes acceptance of the modified terms.</p>

<h3>8. Contact Information</h3>
<p>If you have questions about these Terms of Service, please contact us at {{contact_email}}.</p>",
                Description = "Terms and conditions for using Bakkah Holding Ltd services.",
                MetaTitle = "Terms of Service - Bakkah Holding Ltd",
                MetaDescription = "Read our terms of service to understand the rules and regulations governing the use of Bakkah Holding Ltd' website and services.",
                IsActive = true
            },
            new()
            {
                Title = "Privacy Policy",
                Slug = "privacy-policy",
                Content = @"<h2>Privacy Policy</h2>
<p>Last updated: January 2024</p>

<h3>1. Information We Collect</h3>
<p>We collect information you provide directly to us, such as when you create an account, submit an inquiry, or contact us. This may include your name, email address, phone number, and property preferences.</p>

<h3>2. How We Use Your Information</h3>
<p>We use the information we collect to:</p>
<ul>
<li>Provide, maintain, and improve our services</li>
<li>Process transactions and send related information</li>
<li>Send promotional communications (with your consent)</li>
<li>Respond to your comments and questions</li>
<li>Analyze usage patterns to improve our website</li>
</ul>

<h3>3. Information Sharing</h3>
<p>We do not sell, trade, or rent your personal information to third parties. We may share information with trusted partners who assist us in operating our website and conducting our business.</p>

<h3>4. Data Security</h3>
<p>We implement appropriate security measures to protect your personal information. However, no method of transmission over the internet is 100% secure.</p>

<h3>5. Cookies</h3>
<p>We use cookies to enhance your experience on our website. You can choose to disable cookies through your browser settings, though this may affect functionality.</p>

<h3>6. Your Rights</h3>
<p>You have the right to access, correct, or delete your personal information. Contact us to exercise these rights.</p>

<h3>7. Changes to This Policy</h3>
<p>We may update this privacy policy from time to time. We will notify you of any changes by posting the new policy on this page.</p>

<h3>8. Contact Us</h3>
<p>If you have questions about this Privacy Policy, please contact us at {{contact_email}}.</p>",
                Description = "Our privacy policy explains how we collect, use, and protect your information.",
                MetaTitle = "Privacy Policy - Bakkah Holding Ltd",
                MetaDescription = "Learn how Bakkah Holding Ltd collects, uses, and protects your personal information. Read our comprehensive privacy policy.",
                IsActive = true
            },
            new()
            {
                Title = "Contact Us",
                Slug = "contact",
                Content = @"<h2>Get in Touch</h2>
<p>We'd love to hear from you! Whether you have a question about our properties, need help finding your dream home, or want to discuss selling your property, our team is here to help.</p>

<p>Our address, phone number, email and office hours are shown on this page and are managed by our team.</p>",
                Description = "Contact Bakkah Holding Ltd for all your real estate needs.",
                MetaTitle = "Contact Us - Bakkah Holding Ltd",
                MetaDescription = "Get in touch with Bakkah Holding Ltd. Find our contact information, office hours, and location.",
                IsActive = true
            },
            new()
            {
                Title = "Services",
                Slug = "services",
                Content = @"<h2>Our Services</h2>
<p>Bakkah Holding Ltd offers a comprehensive range of real estate services to meet all your property needs.</p>

<h3>Property Sales</h3>
<p>Whether you're buying or selling, our experienced agents will guide you through every step of the process. We offer market analysis, property valuation, and expert negotiation services.</p>

<h3>Property Rentals</h3>
<p>Looking for a rental property? We have an extensive portfolio of residential and commercial properties available for rent. Our team will help you find the perfect space.</p>

<h3>Property Management</h3>
<p>Let us handle the day-to-day management of your investment property. Our services include tenant screening, rent collection, maintenance coordination, and regular property inspections.</p>

<h3>Investment Consulting</h3>
<p>Make informed investment decisions with our expert guidance. We provide market insights, ROI analysis, and investment strategy planning.</p>

<h3>Home Valuation</h3>
<p>Get an accurate assessment of your property's market value. Our comprehensive valuation service considers all factors affecting your property's worth.</p>",
                Description = "Explore our comprehensive real estate services including sales, rentals, and property management.",
                MetaTitle = "Our Services - Bakkah Holding Ltd",
                MetaDescription = "Discover the full range of real estate services offered by Bakkah Holding Ltd, from property sales to management.",
                IsActive = true
            },
            new()
            {
                Title = "Cookie Policy",
                Slug = "cookie-policy",
                Content = @"<h2>Cookie Policy</h2>
<p>Last updated: January 2024</p>

<h3>What Are Cookies?</h3>
<p>Cookies are small text files that are stored on your device when you visit our website. They help us provide you with a better experience by remembering your preferences and understanding how you use our site.</p>

<h3>Types of Cookies We Use</h3>
<ul>
<li><strong>Essential Cookies:</strong> Required for the website to function properly.</li>
<li><strong>Analytics Cookies:</strong> Help us understand how visitors interact with our website.</li>
<li><strong>Preference Cookies:</strong> Remember your settings and preferences.</li>
<li><strong>Marketing Cookies:</strong> Used to deliver relevant advertisements.</li>
</ul>

<h3>Managing Cookies</h3>
<p>You can control and manage cookies through your browser settings. However, disabling certain cookies may affect the functionality of our website.</p>

<h3>Contact Us</h3>
<p>If you have questions about our use of cookies, please contact us at {{contact_email}}.</p>",
                Description = "Learn about how we use cookies on our website.",
                MetaTitle = "Cookie Policy - Bakkah Holding Ltd",
                MetaDescription = "Understand how Bakkah Holding Ltd uses cookies to improve your browsing experience.",
                IsActive = true
            }
        };

        // Get existing page slugs
        var existingSlugs = await context.Pages.Select(p => p.Slug).ToListAsync();

        // Only add pages that don't already exist
        var pagesToAdd = pages.Where(p => !existingSlugs.Contains(p.Slug)).ToList();

        if (pagesToAdd.Any())
        {
            await context.Pages.AddRangeAsync(pagesToAdd);
            await context.SaveChangesAsync();
        }
    }

}
