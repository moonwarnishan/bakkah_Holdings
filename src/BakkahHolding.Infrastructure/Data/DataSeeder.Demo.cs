using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;

namespace BakkahHolding.Infrastructure.Data;

/// <summary>
/// DEMO seed: realistic sample data (fictional Bakkah Holding Ltd real-estate content, English + Bangla) for development only.
/// Runs only when configuration "Seed:Demo" is true and never in the production profile. Every step is idempotent (matched by
/// slug / reference number / email) so it can run on every start-up. Images are generated SVG placeholders under
/// wwwroot/images/demo (no third-party or copyrighted pictures). Parts that need a user account run only when
/// Seed:DemoPassword is configured (never a default password).
/// Split by area: this file (orchestration, users, team, services, properties), .Content (CMS, inbox),
/// .Commerce (bookings, leases, payments, service requests) and .Leads (CRM).
/// </summary>
public static partial class DataSeeder
{
    private const string DemoImg = "/images/demo/";
    private const string DemoCustomerEmail = "demo.customer@bakkahholdings.com";

    /// <summary>Demo accounts created by the demo seed (see docs/RUNBOOK.md). Null members never occur: the whole set is null when no password is configured.</summary>
    private sealed record DemoUsers(ApplicationUser Customer, ApplicationUser Customer2, ApplicationUser Customer3,
        ApplicationUser Agent1, ApplicationUser Agent2, ApplicationUser Provider);

    private static async Task DemoSeedAsync(IServiceProvider sp, ApplicationDbContext context)
    {
        var users = await SeedDemoUsersAsync(sp, context);

        await SeedDemoTeamAsync(context);
        await SeedDemoServicesAsync(context);
        await SeedDemoAgentsAsync(context, users);
        await SeedDemoPropertiesAsync(context);
        await SeedDemoContentAsync(context);
        await SeedDemoInboxAsync(context, users);

        if (users != null)
        {
            await SeedDemoCommerceAsync(context, users);
            await SeedDemoServiceRequestsAsync(context, users);
        }

        await SeedDemoLeadsAsync(context, users);
    }

    // ------------------------------------------------------------------------------------------
    // Users
    // ------------------------------------------------------------------------------------------

    private static async Task<DemoUsers?> SeedDemoUsersAsync(IServiceProvider sp, ApplicationDbContext context)
    {
        var configuration = sp.GetRequiredService<IConfiguration>();
        var userManager = sp.GetRequiredService<UserManager<ApplicationUser>>();
        var password = configuration["Seed:DemoPassword"];

        async Task<ApplicationUser?> Ensure(string email, string first, string last, string role, string phone, string city)
        {
            var user = await userManager.FindByEmailAsync(email);
            if (user == null)
            {
                if (string.IsNullOrWhiteSpace(password)) return null;
                user = new ApplicationUser
                {
                    UserName = email, Email = email, FirstName = first, LastName = last, EmailConfirmed = true,
                    PhoneNumber = phone, City = city, Country = "Bangladesh"
                };
                var created = await userManager.CreateAsync(user, password);
                if (!created.Succeeded) return null;
            }
            if (!await userManager.IsInRoleAsync(user, role)) await userManager.AddToRoleAsync(user, role);
            return user;
        }

        var customer = await Ensure(DemoCustomerEmail, "Demo", "Customer", RoleNames.User, "01700000000", "Dhaka");
        var customer2 = await Ensure("demo.customer2@bakkahholdings.com", "Sabrina", "Rahman", RoleNames.User, "01711000002", "Dhaka");
        var customer3 = await Ensure("demo.customer3@bakkahholdings.com", "Mahmudul", "Karim", RoleNames.User, "01811000003", "Chattogram");
        var agent1 = await Ensure("demo.agent1@bakkahholdings.com", "Nusrat", "Jahan", RoleNames.Agent, "01911000004", "Dhaka");
        var agent2 = await Ensure("demo.agent2@bakkahholdings.com", "Imran", "Hossain", RoleNames.Agent, "01611000005", "Chattogram");
        var provider = await Ensure("demo.provider@bakkahholdings.com", "Shahidul", "Islam", RoleNames.ServiceProvider, "01511000006", "Dhaka");

        if (customer == null || customer2 == null || customer3 == null || agent1 == null || agent2 == null || provider == null) return null;
        return new DemoUsers(customer, customer2, customer3, agent1, agent2, provider);
    }

    // ------------------------------------------------------------------------------------------
    // Team and board
    // ------------------------------------------------------------------------------------------

    private static async Task SeedDemoTeamAsync(ApplicationDbContext context)
    {
        var groups = await context.TeamGroups.IgnoreQueryFilters().Include(g => g.Members).ToListAsync();

        TeamGroup Group(string slug, string en, string bn, int order)
        {
            var g = groups.FirstOrDefault(x => x.Slug == slug);
            if (g != null) return g;
            g = new TeamGroup { Slug = slug, NameEn = en, NameBn = bn, SortOrder = order };
            context.TeamGroups.Add(g);
            groups.Add(g);
            return g;
        }

        void Member(TeamGroup g, string slug, string en, string bn, string roleEn, string roleBn, int order, int avatar,
            string bioEn, string bioBn, string bulletsEn, string bulletsBn)
        {
            if (groups.SelectMany(x => x.Members).Any(m => m.Slug == slug)) return;
            g.Members.Add(new TeamMember
            {
                Slug = slug, NameEn = en, NameBn = bn, RoleEn = roleEn, RoleBn = roleBn, SortOrder = order,
                Photo = $"{DemoImg}avatar-{avatar}.svg", BioParagraphsEn = bioEn, BioParagraphsBn = bioBn,
                BioBulletsEn = bulletsEn, BioBulletsBn = bulletsBn, Email = slug + "@bakkahholdings.com"
            });
        }

        var board = Group("board-of-directors", "Board of Directors", "পরিচালনা পর্ষদ", 10);
        var mgmt = Group("management", "Management", "ব্যবস্থাপনা", 20);
        var sales = Group("sales-and-support", "Sales and Customer Care", "বিক্রয় ও কাস্টমার কেয়ার", 30);

        Member(board, "tanvir-ahmed-chowdhury", "Tanvir Ahmed Chowdhury", "তানভীর আহমেদ চৌধুরী", "Chairman", "চেয়ারম্যান", 10, 1,
            "Tanvir founded Bakkah Holding Ltd with the aim of making quality housing reachable for Bangladeshi families. He has guided the company through three decades of growth in Dhaka and Chattogram.",
            "তানভীর ভালো মানের আবাসন বাংলাদেশি পরিবারের নাগালে আনার লক্ষ্যে বাক্কাহ হোল্ডিং লিমিটেড প্রতিষ্ঠা করেন। ঢাকা ও চট্টগ্রামে তিন দশকের প্রবৃদ্ধিতে তিনি কোম্পানিকে নেতৃত্ব দিয়েছেন।",
            "Over 30 years in real estate\nFellow of the Real Estate and Housing Association\nPatron of community housing programmes",
            "রিয়েল এস্টেট খাতে ৩০ বছরের বেশি অভিজ্ঞতা\nরিয়েল এস্টেট ও হাউজিং অ্যাসোসিয়েশনের ফেলো\nকমিউনিটি হাউজিং কর্মসূচির পৃষ্ঠপোষক");
        Member(board, "farzana-yasmin", "Farzana Yasmin", "ফারজানা ইয়াসমিন", "Vice Chairperson", "ভাইস চেয়ারপারসন", 20, 2,
            "Farzana leads corporate governance and customer trust initiatives, and chairs the audit committee.",
            "ফারজানা কর্পোরেট গভর্ন্যান্স ও গ্রাহক আস্থা উদ্যোগের নেতৃত্ব দেন এবং অডিট কমিটির সভাপতি।",
            "Chartered accountant\nChairs the audit committee", "চার্টার্ড অ্যাকাউন্ট্যান্ট\nঅডিট কমিটির সভাপতি");
        Member(board, "kamrul-hasan-bhuiyan", "Kamrul Hasan Bhuiyan", "কামরুল হাসান ভূঁইয়া", "Director, Projects", "পরিচালক, প্রকল্প", 30, 3,
            "Kamrul oversees land acquisition and the delivery of every Bakkah residential and commercial project.",
            "কামরুল জমি অধিগ্রহণ এবং বাক্কাহর প্রতিটি আবাসিক ও বাণিজ্যিক প্রকল্পের বাস্তবায়ন তদারকি করেন।",
            "Civil engineer (BUET)\n40+ completed buildings", "সিভিল ইঞ্জিনিয়ার (বুয়েট)\n৪০টির বেশি সম্পন্ন ভবন");
        Member(board, "nasrin-sultana", "Nasrin Sultana", "নাসরিন সুলতানা", "Independent Director", "স্বতন্ত্র পরিচালক", 40, 4,
            "Nasrin brings experience in banking and housing finance to the board.",
            "নাসরিন ব্যাংকিং ও হাউজিং ফাইন্যান্সে অভিজ্ঞতা নিয়ে পর্ষদে অবদান রাখছেন।", null!, null!);

        Member(mgmt, "arif-mahmud", "Arif Mahmud", "আরিফ মাহমুদ", "Managing Director", "ব্যবস্থাপনা পরিচালক", 10, 5,
            "Arif runs day-to-day operations across sales, projects, property management and customer care.",
            "আরিফ বিক্রয়, প্রকল্প, সম্পত্তি ব্যবস্থাপনা ও কাস্টমার কেয়ারের দৈনন্দিন কার্যক্রম পরিচালনা করেন।",
            "MBA, Institute of Business Administration\n20 years in property development", "এমবিএ, ইনস্টিটিউট অব বিজনেস অ্যাডমিনিস্ট্রেশন\nসম্পত্তি উন্নয়নে ২০ বছরের অভিজ্ঞতা");
        Member(mgmt, "shirin-akter", "Shirin Akter", "শিরিন আক্তার", "Chief Financial Officer", "প্রধান আর্থিক কর্মকর্তা", 20, 6,
            "Shirin manages finance, instalment plans and payment reconciliation.",
            "শিরিন অর্থ, কিস্তি পরিকল্পনা ও পেমেন্ট সমন্বয় দেখাশোনা করেন।", null!, null!);
        Member(mgmt, "rezaul-karim", "Rezaul Karim", "রেজাউল করিম", "Head of Sales", "প্রধান, বিক্রয়", 30, 7,
            "Rezaul leads a team of sales consultants and agents serving buyers across Bangladesh.",
            "রেজাউল সারা বাংলাদেশের ক্রেতাদের সেবায় নিয়োজিত বিক্রয় পরামর্শক ও এজেন্টদের নেতৃত্ব দেন।", null!, null!);
        Member(mgmt, "mitu-rahman", "Mitu Rahman", "মিতু রহমান", "Head of Property Management", "প্রধান, সম্পত্তি ব্যবস্থাপনা", 40, 8,
            "Mitu looks after tenants, rent collection, maintenance and service providers.",
            "মিতু ভাড়াটিয়া, ভাড়া আদায়, রক্ষণাবেক্ষণ ও সেবা প্রদানকারীদের দেখাশোনা করেন।", null!, null!);

        Member(sales, "sadia-islam", "Sadia Islam", "সাদিয়া ইসলাম", "Customer Care Manager", "কাস্টমার কেয়ার ম্যানেজার", 10, 9,
            "Sadia and her team answer enquiries in Bangla and English, seven days a week.",
            "সাদিয়া ও তাঁর দল সপ্তাহে সাত দিন বাংলা ও ইংরেজিতে জিজ্ঞাসার উত্তর দেন।", null!, null!);
        Member(sales, "joynal-abedin", "Joynal Abedin", "জয়নাল আবেদীন", "Senior Sales Consultant, Chattogram", "সিনিয়র সেলস কনসালট্যান্ট, চট্টগ্রাম", 20, 10,
            "Joynal leads the Chattogram sales office near Agrabad.",
            "জয়নাল আগ্রাবাদের কাছে চট্টগ্রাম বিক্রয় অফিসের নেতৃত্ব দেন।", null!, null!);

        await context.SaveChangesAsync();
    }

    // ------------------------------------------------------------------------------------------
    // Services marketplace (the production starter catalog already holds names without prices)
    // ------------------------------------------------------------------------------------------

    private static async Task SeedDemoServicesAsync(ApplicationDbContext context)
    {
        // Prices and featured flags for the starter items (only where no price has been set yet).
        var prices = new (string Slug, decimal Price, string UnitEn, string UnitBn, bool Featured)[]
        {
            ("ac-general-service", 1500m, "per unit", "প্রতি ইউনিট", true),
            ("ac-repair", 2500m, "per visit", "প্রতি ভিজিট", false),
            ("leak-repair", 1800m, "per visit", "প্রতি ভিজিট", true),
            ("tap-fitting", 900m, "per fitting", "প্রতি ফিটিং", false),
            ("electrical-inspection", 2000m, "per home", "প্রতি বাসা", true),
            ("switch-and-light-fitting", 450m, "per point", "প্রতি পয়েন্ট", false),
            ("home-deep-cleaning", 6500m, "per 1,200 sqft", "প্রতি ১,২০০ বর্গফুট", true),
            ("office-cleaning", 9000m, "per visit", "প্রতি ভিজিট", false),
            ("interior-painting", 28m, "per sqft", "প্রতি বর্গফুট", true)
        };
        var items = await context.ServiceItems.IgnoreQueryFilters().ToListAsync();
        foreach (var p in prices)
        {
            var item = items.FirstOrDefault(i => i.Slug == p.Slug);
            if (item == null) continue;
            if (item.BasePrice == null)
            {
                item.BasePrice = p.Price; item.PriceUnitEn = p.UnitEn; item.PriceUnitBn = p.UnitBn; item.IsFeatured = p.Featured;
                item.DescriptionEn ??= item.SummaryEn + " Verified professionals, transparent pricing and a service guarantee.";
                item.DescriptionBn ??= item.SummaryBn + " যাচাইকৃত পেশাজীবী, স্বচ্ছ মূল্য ও সার্ভিস গ্যারান্টি।";
            }
        }

        // Extra categories relevant to property owners.
        var existing = (await context.ServiceCategories.IgnoreQueryFilters().Select(c => c.Slug).ToListAsync()).ToHashSet();
        var order = 100;
        void Category(string slug, string en, string bn, string icon, string descEn, string descBn,
            params (string Slug, string En, string Bn, string SumEn, string SumBn, decimal? Price, string UnitEn, string UnitBn, bool Featured)[] list)
        {
            order += 10;
            if (existing.Contains(slug)) return;
            var cat = new ServiceCategory { Slug = slug, NameEn = en, NameBn = bn, Icon = icon, DescriptionEn = descEn, DescriptionBn = descBn, SortOrder = order };
            var i = 0;
            foreach (var x in list)
            {
                cat.Items.Add(new ServiceItem
                {
                    Slug = x.Slug, NameEn = x.En, NameBn = x.Bn, SummaryEn = x.SumEn, SummaryBn = x.SumBn, BasePrice = x.Price,
                    PriceUnitEn = x.UnitEn, PriceUnitBn = x.UnitBn, IsFeatured = x.Featured, SortOrder = (i += 10)
                });
            }
            context.ServiceCategories.Add(cat);
        }

        Category("pest-control", "Pest Control", "পেস্ট কন্ট্রোল", "bug", "Safe treatment for homes and offices.", "বাসা ও অফিসের জন্য নিরাপদ পেস্ট ট্রিটমেন্ট।",
            ("general-pest-control", "General pest control", "সাধারণ পেস্ট কন্ট্রোল", "Cockroach, ant and mosquito treatment.", "তেলাপোকা, পিঁপড়া ও মশার চিকিৎসা।", 3200m, "per home", "প্রতি বাসা", true),
            ("termite-treatment", "Termite treatment", "উইপোকা দমন", "Inspection and anti-termite treatment.", "পরিদর্শন ও উইপোকা দমন চিকিৎসা।", null, "", "", false));
        Category("legal-documentation", "Legal and Documentation", "আইনি ও কাগজপত্র", "file-earmark-text", "Deed checks, mutation and registration support.", "দলিল যাচাই, নামজারি ও রেজিস্ট্রেশন সহায়তা।",
            ("deed-verification", "Deed verification", "দলিল যাচাই", "Legal check of title documents.", "মালিকানা দলিলের আইনি যাচাই।", 12000m, "per property", "প্রতি সম্পত্তি", false),
            ("mutation-support", "Mutation (namjari) support", "নামজারি সহায়তা", "Help with land mutation paperwork.", "জমির নামজারির কাগজপত্র সহায়তা।", null, "", "", false));
        Category("interior-renovation", "Interior and Renovation", "ইন্টেরিয়র ও সংস্কার", "hammer", "Design, woodwork and finishing for your new home.", "নতুন বাসার ডিজাইন, কাঠের কাজ ও ফিনিশিং।",
            ("interior-design-consultation", "Interior design consultation", "ইন্টেরিয়র ডিজাইন পরামর্শ", "On-site visit and a concept proposal.", "সাইট ভিজিট ও কনসেপ্ট প্রস্তাব।", 5000m, "per visit", "প্রতি ভিজিট", true),
            ("kitchen-cabinet-fitting", "Kitchen cabinet fitting", "কিচেন ক্যাবিনেট ফিটিং", "Custom made cabinets, fitted on site.", "কাস্টম ক্যাবিনেট, সাইটে ফিটিং।", null, "", "", false));

        await context.SaveChangesAsync();
    }

    // ------------------------------------------------------------------------------------------
    // Agents and properties
    // ------------------------------------------------------------------------------------------

    private static async Task SeedDemoAgentsAsync(ApplicationDbContext context, DemoUsers? users)
    {
        var existing = (await context.Agents.IgnoreQueryFilters().Select(a => a.Slug).ToListAsync()).ToHashSet();

        void Add(string slug, string name, string email, string phone, int avatar, string specEn, string bioEn, string bioBn, string descBn, string address, string license, bool featured)
        {
            if (existing.Contains(slug)) return;
            context.Agents.Add(new Agent
            {
                Slug = slug, Name = name, Email = email, Phone = phone, WhatsApp = phone, Photo = $"{DemoImg}avatar-{avatar}.svg",
                Specialization = specEn, Description = bioEn, Bio = bioEn, BioBn = bioBn, DescriptionBn = descBn, Address = address,
                LicenseNumber = license, IsFeatured = featured, IsActive = true,
                FacebookUrl = "https://www.facebook.com/", LinkedInUrl = "https://www.linkedin.com/"
            });
        }

        Add("nusrat-jahan", "Nusrat Jahan", "demo.agent1@bakkahholdings.com", "01911000004", 2, "Residential sales, Dhaka",
            "Nusrat helps families find apartments and houses in Gulshan, Banani, Dhanmondi and Bashundhara with honest advice and fast paperwork.",
            "নুসরাত গুলশান, বনানী, ধানমন্ডি ও বসুন্ধরায় সৎ পরামর্শ ও দ্রুত কাগজপত্রের মাধ্যমে পরিবারগুলোকে অ্যাপার্টমেন্ট ও বাড়ি খুঁজে পেতে সহায়তা করেন।",
            "ঢাকায় আবাসিক সম্পত্তি বিক্রয় বিশেষজ্ঞ।", "Gulshan Avenue, Dhaka 1212", "BH-AG-1001", true);
        Add("imran-hossain", "Imran Hossain", "demo.agent2@bakkahholdings.com", "01611000005", 5, "Chattogram residential and commercial",
            "Imran covers Khulshi, Agrabad and Nasirabad in Chattogram, with a focus on offices and family apartments.",
            "ইমরান চট্টগ্রামের খুলশী, আগ্রাবাদ ও নাসিরাবাদে অফিস ও পারিবারিক অ্যাপার্টমেন্টে বিশেষ মনোযোগ দেন।",
            "চট্টগ্রামে আবাসিক ও বাণিজ্যিক সম্পত্তি বিশেষজ্ঞ।", "Agrabad C/A, Chattogram 4100", "BH-AG-1002", true);
        Add("farhana-akter", "Farhana Akter", "farhana.akter@bakkahholdings.com", "01711000007", 6, "Sylhet and Cox's Bazar holiday homes",
            "Farhana specialises in villas in Sylhet and sea-view apartments and plots in Cox's Bazar.",
            "ফারহানা সিলেটের ভিলা এবং কক্সবাজারের সি-ভিউ অ্যাপার্টমেন্ট ও প্লটে বিশেষজ্ঞ।",
            "সিলেট ও কক্সবাজারে হলিডে হোম বিশেষজ্ঞ।", "Zindabazar, Sylhet 3100", "BH-AG-1003", false);
        await context.SaveChangesAsync();

        if (users != null)
        {
            var map = new[] { (users.Agent1, "demo.agent1@bakkahholdings.com"), (users.Agent2, "demo.agent2@bakkahholdings.com") };
            foreach (var (user, email) in map)
            {
                if (user.AgentProfileId != null) continue;
                var agent = await context.Agents.IgnoreQueryFilters().FirstOrDefaultAsync(a => a.Email == email);
                if (agent == null) continue;
                user.AgentProfileId = agent.Id;
                var tracked = await context.Users.FirstAsync(x => x.Id == user.Id);
                tracked.AgentProfileId = agent.Id;
                await context.SaveChangesAsync();
            }
        }
    }

    private static async Task SeedDemoPropertiesAsync(ApplicationDbContext context)
    {
        var types = await context.PropertyTypes.IgnoreQueryFilters().Where(t => t.Slug != null).ToDictionaryAsync(t => t.Slug!, t => t.Id);
        var cats = await context.PropertyCategories.IgnoreQueryFilters().Where(c => c.Slug != null).ToDictionaryAsync(c => c.Slug!, c => c.Id);
        var agents = await context.Agents.IgnoreQueryFilters().Where(a => a.Slug != null).ToDictionaryAsync(a => a.Slug!, a => a.Id);
        var existing = (await context.Properties.IgnoreQueryFilters().Where(p => p.Slug != null).Select(p => p.Slug!).ToListAsync()).ToHashSet();
        int? Type(string s) => types.TryGetValue(s, out var v) ? v : null;
        int? Cat(string s) => cats.TryGetValue(s, out var v) ? v : null;
        int? Agt(string s) => agents.TryGetValue(s, out var v) ? v : null;

        // The three original demo listings: keep their slugs (bookings and tests refer to them), give them realistic content and an agent.
        var legacy = new (string Slug, string Title, string TitleBn, string Desc, string DescBn)[]
        {
            ("demo-apartment-banani", "Luxury 3-bedroom apartment, Banani", "বনানীতে অভিজাত ৩ বেডরুমের অ্যাপার্টমেন্ট",
                "A bright south-facing apartment on the 8th floor of a gated Banani block, with a covered parking space, generator backup and a rooftop garden.",
                "বনানীর সুরক্ষিত ভবনের ৮ম তলায় দক্ষিণমুখী আলোবাতাসপূর্ণ অ্যাপার্টমেন্ট। রয়েছে কভার্ড পার্কিং, জেনারেটর ব্যাকআপ ও ছাদ বাগান।"),
            ("demo-rent-gulshan", "Furnished 3-bedroom flat for rent, Gulshan 2", "গুলশান ২-এ সুসজ্জিত ৩ বেডরুমের ফ্ল্যাট ভাড়া",
                "A semi-furnished flat close to Gulshan Circle 2 with 24-hour security, lift and gas connection. Suitable for a small family or diplomatic staff.",
                "গুলশান সার্কেল ২-এর কাছে আধা-সুসজ্জিত ফ্ল্যাট। ২৪ ঘণ্টা নিরাপত্তা, লিফট ও গ্যাস সংযোগ আছে। ছোট পরিবারের জন্য উপযুক্ত।"),
            ("demo-office-motijheel", "Commercial office space, Motijheel", "মতিঝিলে বাণিজ্যিক অফিস স্পেস",
                "An open-plan office floor in the heart of the Motijheel commercial area, near banks and the stock exchange, with two lifts and a dedicated generator.",
                "মতিঝিল বাণিজ্যিক এলাকার কেন্দ্রে ব্যাংক ও স্টক এক্সচেঞ্জের কাছে ওপেন-প্ল্যান অফিস ফ্লোর। দুটি লিফট ও নিজস্ব জেনারেটর আছে।")
        };
        var legacyProps = await context.Properties.IgnoreQueryFilters().Where(p => p.Slug != null && p.Slug.StartsWith("demo-")).ToListAsync();
        var apt = Type("apartment"); var off = Type("office");
        foreach (var l in legacy)
        {
            var p = legacyProps.FirstOrDefault(x => x.Slug == l.Slug);
            if (p == null) continue;
            if (!p.Title.StartsWith("Demo ")) continue; // already upgraded
            p.Title = l.Title; p.TitleBn = l.TitleBn; p.Description = l.Desc; p.DescriptionBn = l.DescBn;
            p.AgentId ??= Agt(l.Slug == "demo-office-motijheel" ? "imran-hossain" : "nusrat-jahan");
            p.PropertyTypeId = l.Slug == "demo-office-motijheel" ? off : apt;
            p.PropertyCategoryId = l.Slug == "demo-rent-gulshan" ? Cat("for-rent") : Cat("for-sale");
            p.Address = l.Slug switch { "demo-apartment-banani" => "Road 11, Block D, Banani", "demo-rent-gulshan" => "Road 90, Gulshan 2", _ => "Dilkusha C/A, Motijheel" };
            p.State = "Dhaka"; p.Country = "Bangladesh"; p.FeaturedImage = l.Slug switch { "demo-apartment-banani" => DemoImg + "property-1.svg", "demo-rent-gulshan" => DemoImg + "property-2.svg", _ => DemoImg + "property-3.svg" };
            p.IsFeatured = l.Slug != "demo-office-motijheel";
            p.Facilities = "Lift, Generator, Parking, 24h Security, CCTV";
            p.Latitude = l.Slug == "demo-office-motijheel" ? 23.7330 : 23.7937; p.Longitude = l.Slug == "demo-office-motijheel" ? 90.4172 : 90.4066;
            p.YearBuilt = 2019; p.IsNegotiable = true;
        }

        void Add(string slug, string title, string titleBn, string desc, string descBn, string type, string cat, decimal price, decimal? rent,
            string city, string state, string address, int? beds, int? baths, decimal area, string areaUnit, int year, string agent, int img,
            string facilities, double lat, double lng, bool featured = false, bool premium = false, bool prime = false, int ageDays = 0, int? garages = null, bool negotiable = true)
        {
            if (existing.Contains(slug)) return;
            var p = new Property
            {
                Slug = slug, Title = title, TitleBn = titleBn, Description = desc, DescriptionBn = descBn,
                PropertyTypeId = Type(type), PropertyCategoryId = Cat(cat), Price = price, CurrencyCode = "BDT",
                RentAmount = rent, RentPeriod = rent != null ? RentPeriod.Monthly : null, City = city, State = state, Country = "Bangladesh",
                Address = address, Bedrooms = beds, Bathrooms = baths, Garages = garages, Area = area, AreaUnit = areaUnit, YearBuilt = year,
                AgentId = Agt(agent), FeaturedImage = $"{DemoImg}property-{img}.svg", Facilities = facilities, Latitude = lat, Longitude = lng,
                IsFeatured = featured, IsPremiumListing = premium, IsPrimeLocation = prime, IsVerified = true, IsActive = true, IsNegotiable = negotiable,
                CreatedAt = DateTime.UtcNow.AddDays(-ageDays)
            };
            p.Images.Add(new PropertyImage { ImagePath = p.FeaturedImage!, Caption = title, SortOrder = 0, IsFeatured = true });
            p.Images.Add(new PropertyImage { ImagePath = $"{DemoImg}property-{(img % 12) + 1}.svg", Caption = "Living area", SortOrder = 1 });
            p.Images.Add(new PropertyImage { ImagePath = $"{DemoImg}property-{((img + 4) % 12) + 1}.svg", Caption = "Exterior", SortOrder = 2 });
            context.Properties.Add(p);
        }

        const string flatFac = "Lift, Generator, Parking, 24h Security, CCTV, Gas Line, Rooftop";
        // The three original demo slugs (bookings and the first lease refer to them): created here on a fresh database.
        var l0 = legacy[0]; var l1 = legacy[1]; var l2 = legacy[2];
        Add(l0.Slug, l0.Title, l0.TitleBn, l0.Desc, l0.DescBn, "apartment", "for-sale", 12500000m, null, "Dhaka", "Dhaka", "Road 11, Block D, Banani", 3, 3, 1800, "sqft", 2019,
            "nusrat-jahan", 1, "Lift, Generator, Parking, 24h Security, CCTV, Rooftop Garden", 23.7937, 90.4066, featured: true, prime: true, ageDays: 1, garages: 1);
        Add(l1.Slug, l1.Title, l1.TitleBn, l1.Desc, l1.DescBn, "apartment", "for-rent", 0m, 65000m, "Dhaka", "Dhaka", "Road 90, Gulshan 2", 3, 2, 1500, "sqft", 2019,
            "nusrat-jahan", 2, "Lift, Generator, Parking, 24h Security, Gas Line", 23.7925, 90.4140, featured: true, ageDays: 14);
        Add(l2.Slug, l2.Title, l2.TitleBn, l2.Desc, l2.DescBn, "office", "for-sale", 22000000m, null, "Dhaka", "Dhaka", "Dilkusha C/A, Motijheel", null, 2, 2400, "sqft", 2012,
            "imran-hossain", 3, "Lift, Generator, Parking, CCTV", 23.7330, 90.4172, ageDays: 22);
        Add("bashundhara-duplex-house", "Modern duplex house, Bashundhara R/A", "বসুন্ধরা আবাসিক এলাকায় আধুনিক ডুপ্লেক্স বাড়ি",
            "A four-bedroom duplex on a 5-katha plot with a private garden, drawing and family lounge, servant quarter and double garage.",
            "৫ কাঠার প্লটে চার বেডরুমের ডুপ্লেক্স। ব্যক্তিগত বাগান, ড্রয়িং ও ফ্যামিলি লাউঞ্জ, কাজের লোকের কক্ষ ও ডাবল গ্যারেজ আছে।",
            "house", "for-sale", 28500000m, null, "Dhaka", "Dhaka", "Block D, Bashundhara R/A", 4, 4, 3200, "sqft", 2021, "nusrat-jahan", 4,
            "Garden, Generator, Parking, 24h Security, CCTV, Gas Line", 23.8196, 90.4310, featured: true, premium: true, ageDays: 3, garages: 2);
        Add("dhanmondi-family-flat", "Family flat near Dhanmondi Lake", "ধানমন্ডি লেকের কাছে পারিবারিক ফ্ল্যাট",
            "A well-kept 3-bedroom flat a short walk from Dhanmondi Lake, schools and hospitals. Ready for handover with all utilities connected.",
            "ধানমন্ডি লেক, স্কুল ও হাসপাতালের হাঁটাপথে সুরক্ষিত ৩ বেডরুমের ফ্ল্যাট। সব ইউটিলিটি সংযোগসহ হস্তান্তরের জন্য প্রস্তুত।",
            "apartment", "for-sale", 9800000m, null, "Dhaka", "Dhaka", "Road 8/A, Dhanmondi", 3, 2, 1450, "sqft", 2018, "nusrat-jahan", 5, flatFac, 23.7461, 90.3742, ageDays: 12);
        Add("gulshan-sky-penthouse", "Sky penthouse with terrace, Gulshan 1", "গুলশান ১-এ টেরেস সহ স্কাই পেন্টহাউস",
            "A 4,100 sqft penthouse with a private terrace, panoramic views of Gulshan Lake, a home office and two reserved parking slots.",
            "৪,১০০ বর্গফুটের পেন্টহাউস। ব্যক্তিগত টেরেস, গুলশান লেকের প্যানোরামিক দৃশ্য, হোম অফিস ও দুটি সংরক্ষিত পার্কিং।",
            "penthouse", "for-sale", 65000000m, null, "Dhaka", "Dhaka", "Road 45, Gulshan 1", 5, 5, 4100, "sqft", 2022, "nusrat-jahan", 6,
            "Terrace, Lift, Generator, Gym, Swimming Pool, 24h Security", 23.7808, 90.4167, featured: true, premium: true, prime: true, ageDays: 6, garages: 2);
        Add("khulshi-hillside-apartment", "Hillside apartment, Khulshi", "খুলশীতে পাহাড়ঘেঁষা অ্যাপার্টমেন্ট",
            "Quiet 3-bedroom apartment in Khulshi with hill views, close to Chattogram's best schools and the Zakir Hossain Road shopping area.",
            "খুলশীর শান্ত পরিবেশে পাহাড়ের দৃশ্যসহ ৩ বেডরুমের অ্যাপার্টমেন্ট। চট্টগ্রামের সেরা স্কুল ও জাকির হোসেন রোডের শপিং এলাকার কাছে।",
            "apartment", "for-sale", 8400000m, null, "Chattogram", "Chattogram", "Road 2, Khulshi", 3, 3, 1600, "sqft", 2020, "imran-hossain", 7, flatFac, 22.3598, 91.8102, featured: true, ageDays: 9);
        Add("agrabad-office-floor", "Office floor for rent, Agrabad C/A", "আগ্রাবাদ বাণিজ্যিক এলাকায় অফিস ফ্লোর ভাড়া",
            "A 2,000 sqft office floor with partitioned rooms, reception, conference room and fibre internet ready, minutes from the port and banks.",
            "২,০০০ বর্গফুটের অফিস ফ্লোর। পার্টিশন করা কক্ষ, রিসেপশন, কনফারেন্স রুম ও ফাইবার ইন্টারনেট প্রস্তুত। বন্দর ও ব্যাংকের কাছে।",
            "office", "for-rent", 0m, 120000m, "Chattogram", "Chattogram", "Sheikh Mujib Road, Agrabad", null, 3, 2000, "sqft", 2017, "imran-hossain", 8,
            "Lift, Generator, Parking, Conference Room, Fibre Internet", 22.3248, 91.8128, ageDays: 15);
        Add("sylhet-upashahar-villa", "Garden villa, Upashahar Sylhet", "সিলেট উপশহরে বাগানসহ ভিলা",
            "A spacious villa among tea-garden-style landscaping with a large lawn, five bedrooms and a covered veranda, in Sylhet's quiet Upashahar.",
            "সিলেটের শান্ত উপশহরে চা-বাগানের আদলে সাজানো বড় লন, পাঁচ বেডরুম ও ঢাকা বারান্দাসহ প্রশস্ত ভিলা।",
            "villa", "for-sale", 32000000m, null, "Sylhet", "Sylhet", "Block E, Upashahar", 5, 4, 3800, "sqft", 2019, "farhana-akter", 9,
            "Garden, Lawn, Generator, Parking, 24h Security", 24.9045, 91.8611, featured: true, premium: true, ageDays: 5, garages: 2);
        Add("coxs-bazar-sea-view-apartment", "Sea-view apartment, Kolatoli, Cox's Bazar", "কক্সবাজার কলাতলীতে সি-ভিউ অ্যাপার্টমেন্ট",
            "A holiday apartment 300 metres from the beach with a sea-facing balcony, shared pool and managed rental option when you are away.",
            "সৈকত থেকে ৩০০ মিটার দূরে সমুদ্রমুখী বারান্দা, শেয়ার্ড পুল ও অনুপস্থিতিতে ভাড়া ব্যবস্থাপনার সুযোগসহ হলিডে অ্যাপার্টমেন্ট।",
            "apartment", "for-sale", 11500000m, null, "Cox's Bazar", "Chattogram", "Kolatoli Road, Cox's Bazar", 2, 2, 1100, "sqft", 2023, "farhana-akter", 10,
            "Lift, Swimming Pool, Generator, Sea View, 24h Security", 21.4272, 91.9786, featured: true, prime: true, ageDays: 2);
        Add("coxs-bazar-beachside-land", "Beachside land plot, Himchari road", "হিমছড়ি সড়কে সৈকতঘেঁষা জমির প্লট",
            "A 10-katha plot with clear title and mutation completed, ideal for a boutique resort or a private beach house, close to the marine drive.",
            "পরিষ্কার মালিকানা ও নামজারি সম্পন্ন ১০ কাঠার প্লট। বুটিক রিসোর্ট বা ব্যক্তিগত সৈকত বাড়ির জন্য আদর্শ, মেরিন ড্রাইভের কাছে।",
            "land", "for-sale", 18000000m, null, "Cox's Bazar", "Chattogram", "Himchari Road, Cox's Bazar", null, null, 7200, "sqft", 0, "farhana-akter", 11,
            "Road Access, Electricity, Gas Nearby, Clear Title", 21.3910, 91.9980, ageDays: 20);
        Add("mirpur-flat-for-rent", "2-bedroom flat for rent, Mirpur 10", "মিরপুর ১০-এ ২ বেডরুমের ফ্ল্যাট ভাড়া",
            "An affordable 2-bedroom flat near Mirpur 10 metro station with lift, gas and a caretaker, ideal for a small family.",
            "মিরপুর ১০ মেট্রো স্টেশনের কাছে লিফট, গ্যাস ও কেয়ারটেকারসহ সাশ্রয়ী ২ বেডরুমের ফ্ল্যাট। ছোট পরিবারের জন্য আদর্শ।",
            "apartment", "for-rent", 0m, 28000m, "Dhaka", "Dhaka", "Section 10, Mirpur", 2, 2, 950, "sqft", 2016, "nusrat-jahan", 12, "Lift, Gas Line, Caretaker, Metro Nearby", 23.8069, 90.3687, ageDays: 8);
        Add("sylhet-zindabazar-flat-rent", "Apartment for rent, Zindabazar Sylhet", "সিলেট জিন্দাবাজারে অ্যাপার্টমেন্ট ভাড়া",
            "A 3-bedroom apartment in the middle of Sylhet city, walking distance to shops, restaurants and the main bus stand.",
            "সিলেট শহরের মাঝখানে দোকান, রেস্টুরেন্ট ও প্রধান বাস স্ট্যান্ডের হাঁটাপথে ৩ বেডরুমের অ্যাপার্টমেন্ট।",
            "apartment", "for-rent", 0m, 22000m, "Sylhet", "Sylhet", "Zindabazar, Sylhet", 3, 2, 1250, "sqft", 2015, "farhana-akter", 1, "Lift, Generator, Gas Line", 24.8949, 91.8687, ageDays: 18);
        Add("bashundhara-flat-for-rent", "Executive 3-bedroom flat for rent, Bashundhara", "বসুন্ধরায় এক্সিকিউটিভ ৩ বেডরুমের ফ্ল্যাট ভাড়া",
            "A modern flat in a gated Bashundhara community with a children's play area, mosque and community hall.",
            "বসুন্ধরার সুরক্ষিত কমিউনিটিতে আধুনিক ফ্ল্যাট, শিশুদের খেলার জায়গা, মসজিদ ও কমিউনিটি হল আছে।",
            "apartment", "for-rent", 0m, 45000m, "Dhaka", "Dhaka", "Block B, Bashundhara R/A", 3, 3, 1500, "sqft", 2020, "nusrat-jahan", 2, flatFac, 23.8103, 90.4290, ageDays: 25);
        Add("khulna-shop-for-sale", "Ground-floor shop, Sonadanga Khulna", "খুলনা সোনাডাঙ্গায় নিচতলায় দোকান",
            "A busy-road ground-floor commercial shop of 650 sqft with mezzanine, steady footfall and an established tenant history.",
            "ব্যস্ত সড়কের পাশে মেজানাইনসহ ৬৫০ বর্গফুটের নিচতলার বাণিজ্যিক দোকান। ক্রেতা চলাচল স্থির ও ভাড়াটিয়ার ইতিহাস রয়েছে।",
            "commercial", "for-sale", 14000000m, null, "Khulna", "Khulna", "Sonadanga Main Road, Khulna", null, 1, 650, "sqft", 2014, "imran-hossain", 3, "Mezzanine, Generator, Road Frontage", 22.8137, 89.5428, ageDays: 30);

        await context.SaveChangesAsync();
    }
}
