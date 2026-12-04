using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;

namespace BakkahHolding.Infrastructure.Data;

/// <summary>
/// PRODUCTION seed: everything the live site needs and nothing demo. Idempotent and additive.
/// A price-free starter service catalog is seeded once (admins own it afterwards).
/// </summary>
public static partial class DataSeeder
{
    private static async Task ProductionSeedAsync(IServiceProvider sp, ApplicationDbContext context, IConfiguration configuration)
    {
        var userManager = sp.GetRequiredService<UserManager<ApplicationUser>>();
        var roleManager = sp.GetRequiredService<RoleManager<IdentityRole>>();

        await SeedRolesAndPermissionsAsync(roleManager, context);

        // Super admin (password only from configuration, never from source code)
        await SeedAdminUserAsync(userManager, configuration["Seed:AdminPassword"]);

        await SeedLookupsAndPagesAsync(context);
        await SeedPageTranslationsAsync(context);

        // Default site configuration rows (existing values are never overwritten)
        await sp.GetRequiredService<ISiteSettings>().EnsureDefaultsAsync();

        await SeedDefaultMenusAsync(context);
        await BakkahHolding.Infrastructure.Services.ServiceMarketplace.ServicesStarterSeed.SeedAsync(context);

        // Leads: default pipeline stages, sources and lost reasons (idempotent). Lead / AI settings need no seed rows:
        // missing rows fall back to the neutral model defaults and rows are written when an admin saves the screen.
        await BakkahHolding.Infrastructure.Services.Leads.LeadStarterSeed.SeedAsync(context);
    }

    // ------------------------------------------------------------------------------------------
    // Roles and permissions
    // ------------------------------------------------------------------------------------------

    private static async Task SeedRolesAndPermissionsAsync(RoleManager<IdentityRole> roleManager, ApplicationDbContext context)
    {
        // The pre-permission "Admin" role becomes SuperAdmin; members keep their membership (same role id).
        if (!await roleManager.RoleExistsAsync(RoleNames.SuperAdmin))
        {
            var legacy = await roleManager.FindByNameAsync(RoleNames.LegacyAdmin);
            if (legacy != null)
            {
                legacy.Name = RoleNames.SuperAdmin;
                await roleManager.UpdateAsync(legacy);
            }
        }

        foreach (var name in RoleNames.SystemRoles)
        {
            if (!await roleManager.RoleExistsAsync(name))
            {
                await roleManager.CreateAsync(new IdentityRole(name));
            }
        }

        // Once a catalog snapshot exists (G4) system roles are never re-seeded: only permissions that are new
        // since the last sync are granted (below), so a permission an admin removed is not added back.
        var baselined = await BakkahHolding.Infrastructure.Services.Roles.PermissionCatalogSync.HasBaselineAsync(context);

        foreach (var (roleName, grants) in Permissions.DefaultRoleGrants)
        {
            var role = await roleManager.FindByNameAsync(roleName);
            if (role == null) continue;

            var existing = await context.RoleClaims
                .Where(c => c.RoleId == role.Id && c.ClaimType == RoleNames.PermissionClaimType)
                .Select(c => c.ClaimValue)
                .ToListAsync();

            // SuperAdmin is always synced (new permissions appear automatically). Every other system role
            // is seeded once; after that the admin owns its matrix and we never overwrite it.
            var isSuper = RoleNames.IsProtected(roleName);
            if (!isSuper && (baselined || existing.Count > 0)) continue;

            var have = existing.Where(v => v != null).ToHashSet(StringComparer.Ordinal);
            foreach (var key in grants.Where(k => !have.Contains(k)))
            {
                context.RoleClaims.Add(new IdentityRoleClaim<string>
                {
                    RoleId = role.Id,
                    ClaimType = RoleNames.PermissionClaimType,
                    ClaimValue = key
                });
            }
        }

        await context.SaveChangesAsync();

        // Versioned sync: grant only permissions new since the last synced catalog to system roles; records the
        // snapshot (first run: baseline only). Custom roles are never touched.
        await BakkahHolding.Infrastructure.Services.Roles.PermissionCatalogSync.SyncAsync(context);
    }

    private static async Task SeedAdminUserAsync(UserManager<ApplicationUser> userManager, string? adminPassword)
    {
        var adminUser = await userManager.FindByEmailAsync(AppConstants.DefaultAdmin.Email);

        // The first admin is created only when Seed:AdminPassword is configured (appsettings.Secrets.json or
        // env var Seed__AdminPassword). The old hard-coded password was public in the repository.
        if (adminUser == null && !string.IsNullOrWhiteSpace(adminPassword))
        {
            adminUser = new ApplicationUser
            {
                UserName = AppConstants.DefaultAdmin.Email,
                Email = AppConstants.DefaultAdmin.Email,
                FirstName = AppConstants.DefaultAdmin.FirstName,
                LastName = AppConstants.DefaultAdmin.LastName,
                EmailConfirmed = true
            };

            var result = await userManager.CreateAsync(adminUser, adminPassword);
            if (!result.Succeeded) return;
        }

        if (adminUser != null && !await userManager.IsInRoleAsync(adminUser, RoleNames.SuperAdmin))
        {
            await userManager.AddToRoleAsync(adminUser, RoleNames.SuperAdmin);
        }
    }

    // ------------------------------------------------------------------------------------------
    // Default header / footer menus (only when no menu rows exist: afterwards admins own them)
    // ------------------------------------------------------------------------------------------

    private static async Task SeedDefaultMenusAsync(ApplicationDbContext context)
    {
        if (await context.MenuItems.IgnoreQueryFilters().AnyAsync()) return;

        var header = new (string en, string bn, string url)[]
        {
            ("Home", "হোম", "/"),
            ("Properties", "প্রপার্টি", "/Property"),
            ("Projects", "প্রকল্প", "/Project"),
            ("Services", "সেবা", "/services"),
            ("Team", "টিম", "/team"),
            ("Blog", "ব্লগ", "/Blog"),
            ("Contact", "যোগাযোগ", "/Contact"),
        };
        var order = 10;
        foreach (var h in header)
        {
            context.MenuItems.Add(new MenuItem { Location = MenuLocation.Header, LabelEn = h.en, LabelBn = h.bn, Url = h.url, SortOrder = order });
            order += 10;
        }

        var columns = new (string en, string bn, (string en, string bn, string url)[] links)[]
        {
            ("Company", "প্রতিষ্ঠান", new[]
            {
                ("About Us", "আমাদের সম্পর্কে", "/Page/About"),
                ("Our Team", "আমাদের টিম", "/team"),
                ("Careers", "ক্যারিয়ার", "/Career"),
                ("FAQs", "সাধারণ জিজ্ঞাসা", "/FAQ"),
                ("Contact", "যোগাযোগ", "/Contact"),
            }),
            ("Explore", "অন্বেষণ", new[]
            {
                ("Properties", "প্রপার্টি", "/Property"),
                ("Projects", "প্রকল্প", "/Project"),
                ("Services", "সেবা", "/services"),
                ("Agents", "এজেন্ট", "/Agents"),
                ("Blog", "ব্লগ", "/Blog"),
            }),
            ("Legal", "আইনি", new[]
            {
                ("Terms of Service", "সেবার শর্তাবলী", "/Page/Show?slug=terms-of-services"),
                ("Privacy Policy", "গোপনীয়তা নীতি", "/Page/Show?slug=privacy-policy"),
                ("Cookie Policy", "কুকি নীতি", "/Page/Show?slug=cookie-policy"),
            }),
        };

        var colOrder = 10;
        foreach (var col in columns)
        {
            var parent = new MenuItem { Location = MenuLocation.Footer, LabelEn = col.en, LabelBn = col.bn, SortOrder = colOrder };
            context.MenuItems.Add(parent);
            colOrder += 10;
            var linkOrder = 10;
            foreach (var l in col.links)
            {
                parent.Children.Add(new MenuItem { Location = MenuLocation.Footer, LabelEn = l.en, LabelBn = l.bn, Url = l.url, SortOrder = linkOrder });
                linkOrder += 10;
            }
        }

        await context.SaveChangesAsync();
    }

    // ------------------------------------------------------------------------------------------
    // Bangla versions of the seeded legal / info pages (only where Bangla is still empty)
    // ------------------------------------------------------------------------------------------

    private static async Task SeedPageTranslationsAsync(ApplicationDbContext context)
    {
        var translations = new Dictionary<string, (string title, string description, string content)>
        {
            ["about"] = ("আমাদের সম্পর্কে",
                "বাক্কাহ হোল্ডিং লিমিটেড এবং রিয়েল এস্টেটে আমাদের প্রতিশ্রুতি সম্পর্কে জানুন।",
                "<h2>বাক্কাহ হোল্ডিং লিমিটেডে স্বাগতম</h2>" +
                "<p>বাক্কাহ হোল্ডিং লিমিটেড একটি রিয়েল এস্টেট প্রতিষ্ঠান, যা আপনাকে স্বপ্নের ঠিকানা খুঁজে পেতে সহায়তা করে। আমরা সততা, পেশাদারিত্ব এবং ব্যক্তিগত সেবার মাধ্যমে আস্থা অর্জন করেছি।</p>" +
                "<h3>আমাদের লক্ষ্য</h3><p>গ্রাহকের প্রত্যাশা ছাড়িয়ে যাওয়া রিয়েল এস্টেট সেবা দেওয়া। আমরা বিশ্বাস, স্বচ্ছতা এবং গ্রাহকের প্রয়োজন গভীরভাবে বোঝার ভিত্তিতে দীর্ঘস্থায়ী সম্পর্ক গড়ি।</p>" +
                "<h3>কেন আমাদের বেছে নেবেন?</h3><ul>" +
                "<li><strong>দক্ষ দল:</strong> স্থানীয় বাজার সম্পর্কে গভীর জ্ঞানসম্পন্ন প্রশিক্ষিত পেশাজীবী।</li>" +
                "<li><strong>ব্যক্তিগত সেবা:</strong> আপনার প্রয়োজন ও পছন্দ বুঝে পরামর্শ।</li>" +
                "<li><strong>বিস্তৃত সংগ্রহ:</strong> প্রতিটি বাজেট ও জীবনযাত্রার জন্য প্রপার্টি।</li>" +
                "<li><strong>স্বচ্ছ প্রক্রিয়া:</strong> শুরু থেকে শেষ পর্যন্ত পরিষ্কার যোগাযোগ ও সৎ পরামর্শ।</li></ul>"),
            ["terms-of-services"] = ("সেবার শর্তাবলী",
                "বাক্কাহ হোল্ডিং লিমিটেডের ওয়েবসাইট ও সেবা ব্যবহারের শর্তাবলী।",
                "<h2>সেবার শর্তাবলী</h2>" +
                "<h3>১. শর্ত মেনে নেওয়া</h3><p>এই ওয়েবসাইট ব্যবহার করে আপনি এই শর্তাবলী মেনে নিচ্ছেন। শর্তে সম্মত না হলে অনুগ্রহ করে সাইটটি ব্যবহার করবেন না।</p>" +
                "<h3>২. তথ্যের নির্ভুলতা</h3><p>প্রপার্টির তথ্য, মূল্য ও প্রাপ্যতা যথাসম্ভব নির্ভুল রাখার চেষ্টা করা হয়, তবে পূর্ব নোটিশ ছাড়াই তা পরিবর্তিত হতে পারে।</p>" +
                "<h3>৩. বুকিং ও পেমেন্ট</h3><p>বুকিং ও পেমেন্ট সংক্রান্ত শর্ত প্রতিটি বুকিং, কিস্তি পরিকল্পনা বা ভাড়া চুক্তিতে উল্লেখ থাকে। অনলাইন পেমেন্ট নিরাপদ পেমেন্ট গেটওয়ের মাধ্যমে সম্পন্ন হয়।</p>" +
                "<h3>৪. ব্যবহারকারীর দায়িত্ব</h3><p>আপনার অ্যাকাউন্টের তথ্য সঠিক রাখা এবং পাসওয়ার্ড গোপন রাখা আপনার দায়িত্ব।</p>" +
                "<h3>৫. যোগাযোগ</h3><p>এই শর্তাবলী সম্পর্কে প্রশ্ন থাকলে আমাদের সঙ্গে যোগাযোগ করুন।</p>"),
            ["privacy-policy"] = ("গোপনীয়তা নীতি",
                "আমরা কীভাবে আপনার ব্যক্তিগত তথ্য সংগ্রহ, ব্যবহার ও সুরক্ষিত রাখি।",
                "<h2>গোপনীয়তা নীতি</h2>" +
                "<h3>আমরা যে তথ্য সংগ্রহ করি</h3><p>নাম, ইমেইল, ফোন নম্বর, ঠিকানা এবং বুকিং বা সেবার অনুরোধের সময় আপনার দেওয়া তথ্য।</p>" +
                "<h3>তথ্যের ব্যবহার</h3><p>সেবা প্রদান, বুকিং ও পেমেন্ট প্রক্রিয়া, যোগাযোগ এবং সেবার মান উন্নয়নে আপনার তথ্য ব্যবহার করা হয়।</p>" +
                "<h3>পেমেন্ট তথ্য</h3><p>কার্ড বা মোবাইল ব্যাংকিংয়ের তথ্য আমরা সংরক্ষণ করি না; তা পেমেন্ট গেটওয়ে সরাসরি প্রক্রিয়া করে।</p>" +
                "<h3>তথ্য সুরক্ষা</h3><p>অননুমোদিত প্রবেশ থেকে আপনার তথ্য রক্ষায় আমরা যথাযথ প্রযুক্তিগত ও প্রশাসনিক ব্যবস্থা নিই।</p>" +
                "<h3>আপনার অধিকার</h3><p>আপনি আপনার তথ্য দেখা, সংশোধন বা মুছে ফেলার অনুরোধ করতে পারেন।</p>"),
            ["cookie-policy"] = ("কুকি নীতি",
                "আমাদের ওয়েবসাইট কুকি কীভাবে ব্যবহার করে।",
                "<h2>কুকি নীতি</h2>" +
                "<h3>কুকি কী?</h3><p>কুকি ছোট টেক্সট ফাইল, যা আপনার ডিভাইসে সংরক্ষিত হয় এবং আপনার পছন্দ মনে রাখতে সাহায্য করে।</p>" +
                "<h3>আমরা যে কুকি ব্যবহার করি</h3><ul><li>প্রয়োজনীয় কুকি: লগইন ও নিরাপত্তার জন্য।</li><li>পছন্দের কুকি: ভাষা ও ডার্ক মোড মনে রাখার জন্য।</li><li>বিশ্লেষণ কুকি: সাইট ব্যবহারের ধরন বোঝার জন্য।</li></ul>" +
                "<h3>কুকি নিয়ন্ত্রণ</h3><p>ব্রাউজার সেটিংস থেকে আপনি কুকি বন্ধ বা মুছে ফেলতে পারেন; তবে কিছু সুবিধা কাজ নাও করতে পারে।</p>"),
            ["contact"] = ("যোগাযোগ",
                "বাক্কাহ হোল্ডিং লিমিটেডের সঙ্গে যোগাযোগ করুন।",
                "<h2>যোগাযোগ করুন</h2><p>আমাদের সঙ্গে যোগাযোগ করতে নিচের ফর্মটি ব্যবহার করুন অথবা আমাদের অফিসে আসুন। আমরা যত দ্রুত সম্ভব উত্তর দেব।</p>"),
            ["services"] = ("আমাদের সেবা",
                "প্রপার্টি বিক্রয়, ভাড়া ও ব্যবস্থাপনাসহ আমাদের সেবাসমূহ।",
                "<h2>আমাদের সেবা</h2><p>বাক্কাহ হোল্ডিং লিমিটেড প্রপার্টি বিক্রয়, ভাড়া ও ব্যবস্থাপনাসহ আপনার সব রিয়েল এস্টেট প্রয়োজনে সেবা দেয়।</p>"),
        };

        var slugs = translations.Keys.ToList();
        var pages = await context.Pages.Where(p => p.Slug != null && slugs.Contains(p.Slug) && p.TitleBn == null).ToListAsync();
        foreach (var page in pages)
        {
            var t = translations[page.Slug!];
            page.TitleBn = t.title;
            page.DescriptionBn = t.description;
            page.ContentBn = t.content;
            page.MetaTitleBn = t.title + " - বাক্কাহ হোল্ডিং লিমিটেড";
            page.MetaDescriptionBn = t.description;
        }

        if (pages.Count > 0) await context.SaveChangesAsync();
    }
}
