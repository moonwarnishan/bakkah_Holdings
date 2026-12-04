using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;

namespace BakkahHolding.Infrastructure.Data;

/// <summary>
/// DEMO seed: sample data for development only. Runs only when configuration "Seed:Demo" is true and never
/// in the production profile. Everything here is clearly fictional placeholder content.
/// </summary>
public static partial class DataSeeder
{
    private static async Task DemoSeedAsync(IServiceProvider sp, ApplicationDbContext context)
    {
        await SeedDemoTeamAsync(context);
        await SeedDemoServicesAsync(context);
        await SeedDemoPropertiesAsync(context);
        await SeedDemoCommerceAsync(sp, context);
    }

    private const string DemoCustomerEmail = "demo.customer@bakkahholdings.com";

    /// <summary>
    /// Sample customer, booking (purchase, reserved) and lease (rental, with one open invoice).
    /// The customer is created only when Seed:DemoPassword is configured (never a default password);
    /// without it this step is skipped. Property status is set consistently with the sample rows
    /// (Reserved / Rented) because the booking and lease services are not involved in seeding.
    /// </summary>
    private static async Task SeedDemoCommerceAsync(IServiceProvider sp, ApplicationDbContext context)
    {
        var configuration = sp.GetRequiredService<IConfiguration>();
        var userManager = sp.GetRequiredService<UserManager<ApplicationUser>>();

        var user = await userManager.FindByEmailAsync(DemoCustomerEmail);
        var password = configuration["Seed:DemoPassword"];
        if (user == null)
        {
            if (string.IsNullOrWhiteSpace(password)) return;
            user = new ApplicationUser
            {
                UserName = DemoCustomerEmail,
                Email = DemoCustomerEmail,
                FirstName = "Demo",
                LastName = "Customer",
                EmailConfirmed = true
            };
            var created = await userManager.CreateAsync(user, password);
            if (!created.Succeeded) return;
        }
        if (!await userManager.IsInRoleAsync(user, RoleNames.User))
        {
            await userManager.AddToRoleAsync(user, RoleNames.User);
        }

        var sale = await context.Properties.FirstOrDefaultAsync(p => p.Slug == "demo-apartment-banani");
        if (sale != null && !await context.Bookings.IgnoreQueryFilters().AnyAsync(b => b.ReferenceNo == "BK-DEMO-0001"))
        {
            var until = DateTime.UtcNow.AddHours(24);
            context.Bookings.Add(new Booking
            {
                ReferenceNo = "BK-DEMO-0001",
                PropertyId = sale.Id,
                UserId = user.Id,
                Status = BookingStatus.Pending,
                PaymentMode = BookingPaymentMode.Full,
                TotalPrice = sale.Price,
                Currency = "BDT",
                ContactName = "Demo Customer",
                ContactPhone = "01700000000",
                ContactEmail = DemoCustomerEmail,
                Notes = "Demo booking for development.",
                ReservedUntil = until
            });
            sale.Status = PropertyStatus.Reserved;
            sale.ReservedUntil = until;
        }

        var rent = await context.Properties.FirstOrDefaultAsync(p => p.Slug == "demo-rent-gulshan");
        if (rent != null && !await context.Leases.IgnoreQueryFilters().AnyAsync(l => l.PropertyId == rent.Id))
        {
            var today = DateTime.UtcNow.Date;
            var periodStart = new DateTime(today.Year, today.Month, 1);
            var lease = new Lease
            {
                PropertyId = rent.Id,
                TenantUserId = user.Id,
                StartDate = periodStart,
                EndDate = periodStart.AddYears(1).AddDays(-1),
                MonthlyRent = rent.RentAmount ?? 65000m,
                SecurityDeposit = 130000m,
                Currency = "BDT",
                DueDay = 5,
                Status = LeaseStatus.Active,
                Notes = "Demo lease for development."
            };
            lease.Invoices.Add(new RentInvoice
            {
                InvoiceNo = $"RI-DEMO-{periodStart:yyyyMM}",
                PeriodStart = periodStart,
                PeriodEnd = periodStart.AddMonths(1).AddDays(-1),
                DueDate = periodStart.AddDays(4),
                Amount = lease.MonthlyRent,
                Currency = "BDT",
                Status = RentInvoiceStatus.Unpaid
            });
            context.Leases.Add(lease);
            rent.Status = PropertyStatus.Rented;
        }

        await context.SaveChangesAsync();
    }

    private static async Task SeedDemoTeamAsync(ApplicationDbContext context)
    {
        if (await context.TeamGroups.IgnoreQueryFilters().AnyAsync()) return;

        var board = new TeamGroup { Slug = "board-of-directors", NameEn = "Board of Directors", NameBn = "পরিচালনা পর্ষদ", SortOrder = 10 };
        var mgmt = new TeamGroup { Slug = "management", NameEn = "Management", NameBn = "ব্যবস্থাপনা", SortOrder = 20 };
        context.TeamGroups.AddRange(board, mgmt);

        board.Members.Add(new TeamMember
        {
            Slug = "demo-chairperson", NameEn = "Demo Chairperson", NameBn = "ডেমো চেয়ারপারসন", RoleEn = "Chairperson", RoleBn = "চেয়ারপারসন",
            SortOrder = 10, Photo = "/images/agent-placeholder.jpg", BioParagraphsEn = "Sample biography paragraph for development.", BioParagraphsBn = "ডেভেলপমেন্টের জন্য নমুনা পরিচিতি।",
            BioBulletsEn = "Sample highlight one\nSample highlight two", BioBulletsBn = "নমুনা হাইলাইট এক\nনমুনা হাইলাইট দুই"
        });
        board.Members.Add(new TeamMember
        {
            Slug = "demo-director", NameEn = "Demo Director", NameBn = "ডেমো পরিচালক", RoleEn = "Director", RoleBn = "পরিচালক", SortOrder = 20, Photo = "/images/agent-placeholder.jpg",
            BioParagraphsEn = "Sample biography paragraph for development.", BioParagraphsBn = "ডেভেলপমেন্টের জন্য নমুনা পরিচিতি।"
        });
        mgmt.Members.Add(new TeamMember
        {
            Slug = "demo-managing-director", NameEn = "Demo Managing Director", NameBn = "ডেমো ব্যবস্থাপনা পরিচালক", RoleEn = "Managing Director", RoleBn = "ব্যবস্থাপনা পরিচালক",
            SortOrder = 10, Photo = "/images/agent-placeholder.jpg", BioParagraphsEn = "Sample biography paragraph for development.", BioParagraphsBn = "ডেভেলপমেন্টের জন্য নমুনা পরিচিতি।"
        });

        await context.SaveChangesAsync();
    }

    private static async Task SeedDemoServicesAsync(ApplicationDbContext context)
    {
        if (await context.ServiceCategories.IgnoreQueryFilters().AnyAsync()) return;

        var ac = new ServiceCategory { Slug = "ac-servicing", NameEn = "AC Servicing", NameBn = "এসি সার্ভিসিং", Icon = "snow", SortOrder = 10, DescriptionEn = "Cleaning, repair and gas refill.", DescriptionBn = "পরিষ্কার, মেরামত ও গ্যাস রিফিল।" };
        var plumbing = new ServiceCategory { Slug = "plumbing", NameEn = "Plumbing", NameBn = "প্লাম্বিং", Icon = "droplet", SortOrder = 20, DescriptionEn = "Leaks, fittings and pipe work.", DescriptionBn = "লিক, ফিটিংস ও পাইপের কাজ।" };
        context.ServiceCategories.AddRange(ac, plumbing);

        ac.Items.Add(new ServiceItem { Slug = "ac-general-service", NameEn = "AC general service", NameBn = "এসি সাধারণ সার্ভিস", SummaryEn = "Full cleaning and inspection.", SummaryBn = "পূর্ণ পরিষ্কার ও পরিদর্শন।", BasePrice = 1500m, PriceUnitEn = "per unit", PriceUnitBn = "প্রতি ইউনিট", SortOrder = 10, IsFeatured = true });
        plumbing.Items.Add(new ServiceItem { Slug = "leak-repair", NameEn = "Leak repair", NameBn = "লিক মেরামত", SummaryEn = "Locate and fix a leak. Price on request.", SummaryBn = "লিক খুঁজে মেরামত। মূল্য অনুরোধে।", SortOrder = 10 });

        await context.SaveChangesAsync();
    }

    private static async Task SeedDemoPropertiesAsync(ApplicationDbContext context)
    {
        if (await context.Properties.IgnoreQueryFilters().AnyAsync(p => p.Slug != null && p.Slug.StartsWith("demo-"))) return;

        var typeId = await context.PropertyTypes.Select(t => (int?)t.Id).FirstOrDefaultAsync();
        var categoryId = await context.PropertyCategories.Select(c => (int?)c.Id).FirstOrDefaultAsync();

        context.Properties.AddRange(
            new Property
            {
                Title = "Demo apartment for sale, Banani", TitleBn = "ডেমো অ্যাপার্টমেন্ট বিক্রয়, বনানী", Slug = "demo-apartment-banani",
                Description = "Sample listing for development.", DescriptionBn = "ডেভেলপমেন্টের জন্য নমুনা লিস্টিং।",
                Price = 12500000m, CurrencyCode = "BDT", City = "Dhaka", Bedrooms = 3, Bathrooms = 3, Area = 1800, AreaUnit = "sqft",
                FeaturedImage = "/assets/img/defaults/hero-card-1.jpg", PropertyTypeId = typeId, PropertyCategoryId = categoryId, IsVerified = true
            },
            new Property
            {
                Title = "Demo apartment for rent, Gulshan", TitleBn = "ডেমো অ্যাপার্টমেন্ট ভাড়া, গুলশান", Slug = "demo-rent-gulshan",
                Description = "Sample rental for development.", DescriptionBn = "ডেভেলপমেন্টের জন্য নমুনা ভাড়ার প্রপার্টি।",
                Price = 0m, CurrencyCode = "BDT", RentAmount = 65000m, RentPeriod = RentPeriod.Monthly, City = "Dhaka", Bedrooms = 3, Bathrooms = 2, Area = 1500, AreaUnit = "sqft",
                FeaturedImage = "/assets/img/defaults/hero-card-2.jpg", PropertyTypeId = typeId, PropertyCategoryId = categoryId, IsVerified = true
            },
            new Property
            {
                Title = "Demo office space, Motijheel", TitleBn = "ডেমো অফিস স্পেস, মতিঝিল", Slug = "demo-office-motijheel",
                Description = "Sample listing for development.", DescriptionBn = "ডেভেলপমেন্টের জন্য নমুনা লিস্টিং।",
                Price = 22000000m, CurrencyCode = "BDT", City = "Dhaka", Area = 2400, AreaUnit = "sqft",
                FeaturedImage = "/images/property-placeholder.jpg", PropertyTypeId = typeId, PropertyCategoryId = categoryId, IsVerified = true
            });

        await context.SaveChangesAsync();
    }
}
