using Microsoft.EntityFrameworkCore;
using BakkahHolding.Domain.Entities;

namespace BakkahHolding.Infrastructure.Data;

/// <summary>Demo seed: CMS content (projects, blog, FAQ, testimonials, careers, areas, promotions, campaigns) and inbox (newsletter, contacts, consults, applications).</summary>
public static partial class DataSeeder
{
    private static async Task SeedDemoContentAsync(ApplicationDbContext context)
    {
        var now = DateTime.UtcNow;

        // ---- Projects
        var projectSlugs = (await context.Projects.IgnoreQueryFilters().Select(p => p.Slug).ToListAsync()).ToHashSet();
        void Project(string slug, string title, string titleBn, string desc, string descBn, string location, string status, DateTime? completion, int units, int img, bool featured)
        {
            if (projectSlugs.Contains(slug)) return;
            context.Projects.Add(new Project
            {
                Slug = slug, Title = title, TitleBn = titleBn, Description = desc, DescriptionBn = descBn, Location = location, Status = status,
                CompletionDate = completion, TotalUnits = units, FeaturedImage = $"{DemoImg}project-{img}.svg", IsFeatured = featured, IsActive = true
            });
        }
        Project("bakkah-riverside-residences", "Bakkah Riverside Residences", "বাক্কাহ রিভারসাইড রেসিডেন্সেস",
            "A 14-storey residential community in Purbachal New Town with 120 apartments from 1,150 to 2,400 sqft, a central courtyard, a clubhouse and a covered walkway to the lake.",
            "পূর্বাচল নতুন শহরে ১৪ তলা আবাসিক কমিউনিটি। ১,১৫০ থেকে ২,৪০০ বর্গফুটের ১২০টি অ্যাপার্টমেন্ট, কেন্দ্রীয় প্রাঙ্গণ, ক্লাবহাউস ও লেক পর্যন্ত ঢাকা হাঁটার পথ।",
            "Purbachal New Town, Dhaka", "ongoing", new DateTime(now.Year + 2, 6, 30), 120, 1, true);
        Project("bakkah-sea-pearl-tower", "Bakkah Sea Pearl Tower", "বাক্কাহ সি পার্ল টাওয়ার",
            "A beachfront tower in Cox's Bazar with 80 serviced holiday apartments, an infinity pool and a managed rental programme for owners.",
            "কক্সবাজারে সমুদ্রতীরবর্তী টাওয়ার। ৮০টি সার্ভিসড হলিডে অ্যাপার্টমেন্ট, ইনফিনিটি পুল এবং মালিকদের জন্য ব্যবস্থাপিত ভাড়া কর্মসূচি।",
            "Kolatoli Beach Road, Cox's Bazar", "upcoming", new DateTime(now.Year + 3, 12, 31), 80, 2, true);
        Project("bakkah-green-valley-plots", "Bakkah Green Valley Plots", "বাক্কাহ গ্রিন ভ্যালি প্লটস",
            "A completed plotted community near Sylhet with developed roads, drainage, electricity and a community park. Limited plots remain.",
            "সিলেটের কাছে সম্পন্ন প্লট কমিউনিটি। উন্নত সড়ক, নিষ্কাশন, বিদ্যুৎ ও কমিউনিটি পার্ক আছে। সীমিত প্লট বাকি।",
            "Khadim Nagar, Sylhet", "completed", new DateTime(now.Year - 1, 3, 31), 200, 3, false);
        await context.SaveChangesAsync();

        // ---- Blog
        var cats = await context.BlogCategories.IgnoreQueryFilters().ToListAsync();
        BlogCategory BCat(string slug, string name, string bn)
        {
            var c = cats.FirstOrDefault(x => x.Slug == slug);
            if (c != null) return c;
            c = new BlogCategory { Slug = slug, Name = name, NameBn = bn };
            context.BlogCategories.Add(c); cats.Add(c); return c;
        }
        var guides = BCat("buying-guides", "Buying Guides", "ক্রয় গাইড");
        var market = BCat("market-insights", "Market Insights", "বাজার বিশ্লেষণ");
        var living = BCat("home-and-living", "Home and Living", "বাসা ও জীবনযাপন");
        var news = BCat("company-news", "Company News", "কোম্পানির খবর");

        var tags = await context.BlogTags.IgnoreQueryFilters().ToListAsync();
        BlogTag Tag(string slug, string name, string bn)
        {
            var t = tags.FirstOrDefault(x => x.Slug == slug);
            if (t != null) return t;
            t = new BlogTag { Slug = slug, Name = name, NameBn = bn, Description = name };
            context.BlogTags.Add(t); tags.Add(t); return t;
        }
        var tApartment = Tag("apartments", "Apartments", "অ্যাপার্টমেন্ট");
        var tFinance = Tag("home-loans", "Home Loans", "হোম লোন");
        var tInvest = Tag("investment", "Investment", "বিনিয়োগ");
        var tRent = Tag("renting", "Renting", "ভাড়া");
        var tLegal = Tag("legal", "Legal", "আইনি");
        var tDhaka = Tag("dhaka", "Dhaka", "ঢাকা");
        await context.SaveChangesAsync();

        var blogSlugs = (await context.Blogs.IgnoreQueryFilters().Select(b => b.Slug).ToListAsync()).ToHashSet();
        void Post(string slug, string title, string titleBn, string excerpt, string excerptBn, string[] paras, string[] parasBn, BlogCategory cat, BlogTag[] t, int img, int ageDays, bool featured = false)
        {
            if (blogSlugs.Contains(slug)) return;
            var b = new Blog
            {
                Slug = slug, Title = title, TitleBn = titleBn, Excerpt = excerpt, ExcerptBn = excerptBn,
                Content = string.Concat(paras.Select(p => $"<p>{p}</p>")), ContentBn = string.Concat(parasBn.Select(p => $"<p>{p}</p>")),
                Author = "Bakkah Editorial Team", FeaturedImage = $"{DemoImg}blog-{img}.svg", IsPublished = true, IsFeatured = featured,
                PublishedAt = now.AddDays(-ageDays), CreatedAt = now.AddDays(-ageDays), ViewCount = 40 + img * 37, BlogCategoryId = cat.Id
            };
            foreach (var x in t) b.BlogPostTags.Add(new BlogPostTag { TagId = x.Id });
            context.Blogs.Add(b);
        }
        Post("first-time-buyer-checklist-dhaka", "A first-time buyer's checklist for Dhaka apartments", "ঢাকায় প্রথমবার অ্যাপার্টমেন্ট কেনার চেকলিস্ট",
            "Ten things to verify before you pay a booking amount, from title documents to utility connections.", "বুকিং মানি দেওয়ার আগে দলিল থেকে ইউটিলিটি সংযোগ পর্যন্ত যাচাই করার দশটি বিষয়।",
            new[] { "Buying your first apartment is exciting, but the paperwork can feel overwhelming. Start by asking the developer for the land title, mutation record, approved plan from RAJUK and the latest tax receipt.", "Visit the building at different hours to check light, noise and water pressure. Confirm that gas, electricity and sewerage connections are in place or documented in the sales agreement.", "Finally, agree the payment schedule in writing and keep every receipt. Bakkah customers see their instalments and receipts in their account at any time." },
            new[] { "প্রথম অ্যাপার্টমেন্ট কেনা আনন্দের, কিন্তু কাগজপত্র জটিল মনে হতে পারে। শুরুতে ডেভেলপারের কাছে জমির মালিকানা দলিল, নামজারি, রাজউকের অনুমোদিত নকশা ও সর্বশেষ কর রসিদ চান।", "বিভিন্ন সময়ে ভবনটি দেখুন, আলো, শব্দ ও পানির চাপ যাচাই করুন। গ্যাস, বিদ্যুৎ ও পয়ঃনিষ্কাশন সংযোগ আছে কি না বা বিক্রয় চুক্তিতে উল্লেখ আছে কি না নিশ্চিত করুন।", "সবশেষে পেমেন্ট সূচি লিখিতভাবে ঠিক করুন এবং প্রতিটি রসিদ রাখুন। বাক্কাহর গ্রাহকরা যেকোনো সময় নিজের অ্যাকাউন্টে কিস্তি ও রসিদ দেখতে পারেন।" },
            guides, new[] { tApartment, tDhaka, tLegal }, 1, 4, true);
        Post("home-loan-basics-bangladesh", "Home loan basics in Bangladesh", "বাংলাদেশে হোম লোনের মূল বিষয়",
            "How down payments, tenure and interest work, and how an instalment plan with the developer compares.", "ডাউন পেমেন্ট, মেয়াদ ও সুদ কীভাবে কাজ করে এবং ডেভেলপারের কিস্তি পরিকল্পনার সঙ্গে তুলনা।",
            new[] { "Most banks finance up to 70 percent of the property value, with tenure up to 25 years. Compare the effective rate, processing fee and prepayment rules, not only the headline rate.", "A developer instalment plan can be cheaper over a short horizon because it avoids bank processing and legal charges. Use the mortgage calculator on our property pages to compare." },
            new[] { "বেশিরভাগ ব্যাংক সম্পত্তির মূল্যের ৭০ শতাংশ পর্যন্ত ঋণ দেয়, মেয়াদ ২৫ বছর পর্যন্ত। শুধু ঘোষিত সুদ নয়, কার্যকর হার, প্রসেসিং ফি ও অগ্রিম পরিশোধের নিয়ম তুলনা করুন।", "স্বল্প মেয়াদে ডেভেলপারের কিস্তি পরিকল্পনা সস্তা হতে পারে কারণ এতে ব্যাংকের প্রসেসিং ও আইনি খরচ নেই। তুলনার জন্য আমাদের প্রপার্টি পেজের মর্টগেজ ক্যালকুলেটর ব্যবহার করুন।" },
            guides, new[] { tFinance, tInvest }, 2, 10);
        Post("dhaka-rental-market-2026", "Dhaka rental market: what tenants should expect", "ঢাকার ভাড়া বাজার: ভাড়াটিয়াদের কী প্রত্যাশা করা উচিত",
            "Rents in Mirpur, Bashundhara and Gulshan compared, with tips for negotiating a fair lease.", "মিরপুর, বসুন্ধরা ও গুলশানের ভাড়ার তুলনা এবং ন্যায্য চুক্তির জন্য দর কষাকষির পরামর্শ।",
            new[] { "Rents have risen steadily in planned areas such as Bashundhara and Uttara while Mirpur remains the most affordable gateway to the city.", "Always sign a written lease, agree the advance and notice period, and ask for monthly invoices. On Bakkah-managed flats, rent is invoiced and paid online." },
            new[] { "বসুন্ধরা ও উত্তরার মতো পরিকল্পিত এলাকায় ভাড়া ধারাবাহিকভাবে বেড়েছে, আর মিরপুর এখনও শহরে প্রবেশের সবচেয়ে সাশ্রয়ী ঠিকানা।", "সবসময় লিখিত চুক্তি করুন, অগ্রিম ও নোটিশ সময় ঠিক করুন এবং মাসিক চালান চান। বাক্কাহ-পরিচালিত ফ্ল্যাটে ভাড়ার চালান ও পরিশোধ অনলাইনে হয়।" },
            market, new[] { tRent, tDhaka }, 3, 18);
        Post("why-coxs-bazar-second-home", "Why Cox's Bazar is the second-home favourite", "কেন কক্সবাজার দ্বিতীয় বাড়ির প্রথম পছন্দ",
            "Tourism growth, new roads and managed-rental programmes are changing the holiday-home market.", "পর্যটন প্রবৃদ্ধি, নতুন সড়ক ও ব্যবস্থাপিত ভাড়া কর্মসূচি হলিডে হোম বাজার বদলে দিচ্ছে।",
            new[] { "With improved road and rail links, Cox's Bazar now sees year-round visitors. Owners who rent out their apartment while away can offset running costs.", "Look for clear title, an approved building plan and a professional management partner before you buy." },
            new[] { "উন্নত সড়ক ও রেল যোগাযোগের ফলে কক্সবাজারে এখন সারা বছর পর্যটক আসে। অনুপস্থিতিতে অ্যাপার্টমেন্ট ভাড়া দিয়ে মালিকরা রক্ষণাবেক্ষণ খরচ তুলতে পারেন।", "কেনার আগে পরিষ্কার মালিকানা, অনুমোদিত নকশা ও পেশাদার ব্যবস্থাপনা অংশীদার আছে কি না দেখুন।" },
            market, new[] { tInvest, tApartment }, 4, 26);
        Post("keeping-your-ac-healthy", "Keeping your AC healthy through the humid season", "আর্দ্র মৌসুমে এসি ভালো রাখার উপায়",
            "Simple maintenance steps that cut your power bill and avoid breakdowns.", "বিদ্যুৎ বিল কমাতে ও বিকল হওয়া এড়াতে সহজ রক্ষণাবেক্ষণ ধাপ।",
            new[] { "Clean filters every month, service the unit twice a year and never block the outdoor condenser. Book a verified technician from our Services page when you need help." },
            new[] { "প্রতি মাসে ফিল্টার পরিষ্কার করুন, বছরে দুবার সার্ভিস করান এবং বাইরের কনডেন্সার আটকাবেন না। সাহায্য লাগলে আমাদের সার্ভিস পেজ থেকে যাচাইকৃত টেকনিশিয়ান বুক করুন।" },
            living, new[] { tApartment }, 5, 33);
        Post("bakkah-riverside-launch", "Bakkah Riverside Residences opens bookings", "বাক্কাহ রিভারসাইড রেসিডেন্সেসের বুকিং শুরু",
            "Our Purbachal community is open for booking with flexible instalment plans.", "আমাদের পূর্বাচল কমিউনিটির বুকিং নমনীয় কিস্তি পরিকল্পনাসহ শুরু হয়েছে।",
            new[] { "Bakkah Holding Ltd has opened bookings for Riverside Residences in Purbachal New Town. Buyers can choose full payment, a booking deposit or a monthly instalment plan.", "Visit our Gulshan office or request a consultation online to learn more." },
            new[] { "বাক্কাহ হোল্ডিং লিমিটেড পূর্বাচল নতুন শহরে রিভারসাইড রেসিডেন্সেসের বুকিং শুরু করেছে। ক্রেতারা পূর্ণ পেমেন্ট, বুকিং ডিপোজিট বা মাসিক কিস্তি বেছে নিতে পারবেন।", "আরও জানতে আমাদের গুলশান অফিসে আসুন বা অনলাইনে পরামর্শের অনুরোধ করুন।" },
            news, new[] { tApartment, tDhaka }, 6, 40);
        await context.SaveChangesAsync();

        // ---- FAQ
        var faqCats = await context.FAQCategories.IgnoreQueryFilters().ToListAsync();
        FAQCategory FCat(string name, string bn, int order)
        {
            var c = faqCats.FirstOrDefault(x => x.Name == name);
            if (c != null) return c;
            c = new FAQCategory { Name = name, NameBn = bn, Order = order, Description = name };
            context.FAQCategories.Add(c); faqCats.Add(c); return c;
        }
        var buying = FCat("Buying", "ক্রয়", 10);
        var renting = FCat("Renting", "ভাড়া", 20);
        var payments = FCat("Payments and Services", "পেমেন্ট ও সেবা", 30);
        await context.SaveChangesAsync();

        var faqQuestions = (await context.FAQs.IgnoreQueryFilters().Select(f => f.Question).ToListAsync()).ToHashSet();
        var fo = 0;
        void Faq(FAQCategory c, string q, string qb, string a, string ab)
        {
            fo += 10;
            if (faqQuestions.Contains(q)) return;
            context.FAQs.Add(new FAQ { Question = q, QuestionBn = qb, Answer = a, AnswerBn = ab, CategoryId = c.Id, Order = fo });
        }
        Faq(buying, "How do I book a property?", "কীভাবে একটি প্রপার্টি বুক করব?", "Open the property page, choose Book now, select full payment, deposit or instalments and pay online. The unit is reserved for you while payment is completed.", "প্রপার্টি পেজ খুলে বুক করুন বেছে নিন, পূর্ণ পেমেন্ট, ডিপোজিট বা কিস্তি নির্বাচন করে অনলাইনে পরিশোধ করুন। পেমেন্ট সম্পন্ন হওয়া পর্যন্ত ইউনিটটি আপনার জন্য সংরক্ষিত থাকে।");
        Faq(buying, "Is the booking amount refundable?", "বুকিং মানি কি ফেরতযোগ্য?", "Refund terms are stated in your booking agreement. Contact customer care within the cooling-off period to request a refund.", "ফেরতের শর্ত আপনার বুকিং চুক্তিতে উল্লেখ আছে। ফেরতের জন্য নির্ধারিত সময়ের মধ্যে কাস্টমার কেয়ারে যোগাযোগ করুন।");
        Faq(buying, "Do you offer instalment plans?", "আপনারা কি কিস্তির সুবিধা দেন?", "Yes. Choose a down payment and a tenure on the booking page; the schedule and any late fees are shown before you confirm.", "হ্যাঁ। বুকিং পেজে ডাউন পেমেন্ট ও মেয়াদ বেছে নিন; নিশ্চিত করার আগে সূচি ও বিলম্ব ফি দেখানো হয়।");
        Faq(buying, "Are your properties legally verified?", "আপনাদের প্রপার্টি কি আইনিভাবে যাচাইকৃত?", "Listings marked Verified have had their title and approvals checked by our team. We also offer a deed verification service.", "যাচাইকৃত চিহ্নিত লিস্টিংয়ের মালিকানা ও অনুমোদন আমাদের দল যাচাই করেছে। আমরা দলিল যাচাই সেবাও দিই।");
        Faq(renting, "How is rent paid?", "ভাড়া কীভাবে পরিশোধ করা যায়?", "A rent invoice is generated every month. Pay it online from your account using card, mobile wallet or bank transfer.", "প্রতি মাসে ভাড়ার চালান তৈরি হয়। আপনার অ্যাকাউন্ট থেকে কার্ড, মোবাইল ওয়ালেট বা ব্যাংক ট্রান্সফারে অনলাইনে পরিশোধ করুন।");
        Faq(renting, "What happens if I pay rent late?", "দেরিতে ভাড়া দিলে কী হয়?", "After the grace period a late fee may apply as stated in your lease. You will receive reminders before and after the due date.", "গ্রেস পিরিয়ডের পর চুক্তি অনুযায়ী বিলম্ব ফি প্রযোজ্য হতে পারে। নির্ধারিত তারিখের আগে ও পরে আপনি রিমাইন্ডার পাবেন।");
        Faq(renting, "How much is the security deposit?", "সিকিউরিটি ডিপোজিট কত?", "Typically two months' rent. The exact amount is shown on your lease and is returned at the end of the tenancy after inspection.", "সাধারণত দুই মাসের ভাড়া। সঠিক পরিমাণ আপনার চুক্তিতে থাকে এবং মেয়াদ শেষে পরিদর্শনের পর ফেরত দেওয়া হয়।");
        Faq(payments, "Which payment methods are accepted?", "কোন কোন পেমেন্ট পদ্ধতি গ্রহণযোগ্য?", "Cards, bKash, Nagad, Rocket and internet banking through SSLCommerz, and manual bank transfer with a receipt upload.", "এসএসএলকমার্জের মাধ্যমে কার্ড, বিকাশ, নগদ, রকেট ও ইন্টারনেট ব্যাংকিং এবং রসিদ আপলোডসহ ম্যানুয়াল ব্যাংক ট্রান্সফার।");
        Faq(payments, "How do I request a home service?", "কীভাবে বাসার সেবার অনুরোধ করব?", "Open Services, choose a category, and submit the request form. We confirm the price and assign a verified provider.", "সার্ভিস পেজে গিয়ে ক্যাটাগরি বেছে অনুরোধ ফর্ম জমা দিন। আমরা মূল্য নিশ্চিত করে যাচাইকৃত সেবা প্রদানকারী নিযুক্ত করি।");
        Faq(payments, "Where can I see my receipts?", "আমার রসিদ কোথায় দেখব?", "Every payment and receipt is listed under Payments in your account dashboard.", "প্রতিটি পেমেন্ট ও রসিদ আপনার অ্যাকাউন্ট ড্যাশবোর্ডের পেমেন্টস অংশে তালিকাভুক্ত।");
        await context.SaveChangesAsync();

        // ---- Testimonials
        var testimonialNames = (await context.Testimonials.IgnoreQueryFilters().Select(t => t.Name).ToListAsync()).ToHashSet();
        void T(string name, string pos, string posBn, string content, string contentBn, int rating, int avatar)
        {
            if (testimonialNames.Contains(name)) return;
            context.Testimonials.Add(new Testimonial { Name = name, Position = pos, PositionBn = posBn, Content = content, ContentBn = contentBn, Rating = rating, Photo = $"{DemoImg}avatar-{avatar}.svg" });
        }
        T("Rafiqul Islam", "Banker, Dhaka", "ব্যাংকার, ঢাকা", "Bakkah guided us through every document and the instalment plan fitted our budget perfectly. We moved in on the promised date.", "বাক্কাহ প্রতিটি কাগজপত্রে আমাদের সাহায্য করেছে এবং কিস্তি পরিকল্পনা আমাদের বাজেটে ঠিকঠাক মিলেছে। প্রতিশ্রুত তারিখেই আমরা উঠেছি।", 5, 1);
        T("Tasnim Ferdous", "Doctor, Chattogram", "চিকিৎসক, চট্টগ্রাম", "Professional agents and honest advice. I bought my Khulshi apartment without a single surprise.", "পেশাদার এজেন্ট ও সৎ পরামর্শ। কোনো অপ্রত্যাশিত ঝামেলা ছাড়াই খুলশীর অ্যাপার্টমেন্ট কিনেছি।", 5, 2);
        T("Anwar Hossain", "Business owner, Sylhet", "ব্যবসায়ী, সিলেট", "Renting through Bakkah is stress-free. Online invoices, quick maintenance and a responsive manager.", "বাক্কাহর মাধ্যমে ভাড়া নেওয়া ঝামেলামুক্ত। অনলাইন চালান, দ্রুত রক্ষণাবেক্ষণ ও সাড়াদানকারী ম্যানেজার।", 4, 3);
        T("Mehjabin Chowdhury", "Software engineer, Dhaka", "সফটওয়্যার প্রকৌশলী, ঢাকা", "I booked from abroad and followed everything from my dashboard. Transparent and trustworthy.", "বিদেশ থেকে বুক করেছি এবং ড্যাশবোর্ড থেকে সবকিছু অনুসরণ করেছি। স্বচ্ছ ও বিশ্বস্ত।", 5, 4);
        T("Salahuddin Ahmed", "Retired civil servant, Dhaka", "অবসরপ্রাপ্ত সরকারি কর্মকর্তা, ঢাকা", "The AC and plumbing services were on time and fairly priced. I now use Bakkah for everything about my flat.", "এসি ও প্লাম্বিং সেবা সময়মতো এবং ন্যায্য মূল্যে পেয়েছি। এখন বাসার সব কাজে বাক্কাহকেই ব্যবহার করি।", 5, 5);
        T("Nilufar Yasmin", "Entrepreneur, Cox's Bazar", "উদ্যোক্তা, কক্সবাজার", "Our beach plot purchase was smooth and the legal team checked every deed. Highly recommended.", "আমাদের সৈকতের প্লট কেনা ছিল মসৃণ এবং আইনি দল প্রতিটি দলিল যাচাই করেছে। অত্যন্ত সুপারিশযোগ্য।", 4, 6);
        await context.SaveChangesAsync();

        // ---- Careers
        var careerNames = (await context.Careers.IgnoreQueryFilters().Select(c => c.Name).ToListAsync()).ToHashSet();
        void Career(string name, string nameBn, string loc, string salary, string desc, string descBn, string content, string contentBn)
        {
            if (careerNames.Contains(name)) return;
            context.Careers.Add(new Career { Name = name, NameBn = nameBn, Location = loc, Salary = salary, Description = desc, DescriptionBn = descBn, Content = content, ContentBn = contentBn });
        }
        Career("Sales Executive, Real Estate", "সেলস এক্সিকিউটিভ, রিয়েল এস্টেট", "Dhaka (Gulshan)", "BDT 35,000 - 55,000 plus commission",
            "Meet buyers, run site visits and close bookings.", "ক্রেতাদের সঙ্গে সাক্ষাৎ, সাইট ভিজিট পরিচালনা ও বুকিং সম্পন্ন করা।",
            "<p>Requirements: bachelor's degree, 1+ years in sales, fluent Bangla and English, a valid driving licence is a plus.</p><p>We offer a performance bonus, health insurance and training.</p>",
            "<p>যোগ্যতা: স্নাতক ডিগ্রি, বিক্রয়ে ১+ বছরের অভিজ্ঞতা, সাবলীল বাংলা ও ইংরেজি; ড্রাইভিং লাইসেন্স থাকলে ভালো।</p><p>আমরা পারফরম্যান্স বোনাস, স্বাস্থ্য বিমা ও প্রশিক্ষণ দিই।</p>");
        Career("Property Manager", "প্রপার্টি ম্যানেজার", "Chattogram (Agrabad)", "BDT 45,000 - 65,000",
            "Look after tenants, rent collection and maintenance for managed buildings.", "ব্যবস্থাপিত ভবনের ভাড়াটিয়া, ভাড়া আদায় ও রক্ষণাবেক্ষণ দেখাশোনা করা।",
            "<p>Requirements: 3+ years in facility or property management, strong communication, basic accounting.</p>",
            "<p>যোগ্যতা: ফ্যাসিলিটি বা প্রপার্টি ম্যানেজমেন্টে ৩+ বছরের অভিজ্ঞতা, ভালো যোগাযোগ দক্ষতা ও প্রাথমিক হিসাবজ্ঞান।</p>");
        Career("Customer Care Officer (Bangla and English)", "কাস্টমার কেয়ার অফিসার (বাংলা ও ইংরেজি)", "Dhaka (Gulshan)", "BDT 28,000 - 38,000",
            "Answer enquiries by phone, chat and email and follow them up in the CRM.", "ফোন, চ্যাট ও ইমেইলে জিজ্ঞাসার উত্তর দেওয়া এবং সিআরএমে ফলো-আপ করা।",
            "<p>Requirements: excellent communication, comfort with CRM tools, rotating shifts including weekends.</p>",
            "<p>যোগ্যতা: চমৎকার যোগাযোগ দক্ষতা, সিআরএম টুলে স্বাচ্ছন্দ্য, সপ্তাহান্তসহ রোটেটিং শিফট।</p>");
        await context.SaveChangesAsync();

        // ---- Featured areas (property counts from the actual listings)
        var areaSlugs = (await context.FeaturedAreas.IgnoreQueryFilters().Select(a => a.Slug).ToListAsync()).ToHashSet();
        async Task Area(string slug, string name, string bn, string city, string desc, string descBn, int img, int order)
        {
            if (areaSlugs.Contains(slug)) return;
            var count = await context.Properties.CountAsync(p => p.City == city);
            context.FeaturedAreas.Add(new FeaturedArea { Slug = slug, Name = name, NameBn = bn, Description = desc, DescriptionBn = descBn, Image = $"{DemoImg}area-{img}.svg", PropertyCount = count, DisplayOrder = order });
        }
        await Area("dhaka", "Dhaka", "ঢাকা", "Dhaka", "The capital: Gulshan, Banani, Dhanmondi, Bashundhara and Mirpur.", "রাজধানী: গুলশান, বনানী, ধানমন্ডি, বসুন্ধরা ও মিরপুর।", 1, 10);
        await Area("chattogram", "Chattogram", "চট্টগ্রাম", "Chattogram", "The port city: Khulshi, Agrabad and Nasirabad.", "বন্দর নগরী: খুলশী, আগ্রাবাদ ও নাসিরাবাদ।", 2, 20);
        await Area("sylhet", "Sylhet", "সিলেট", "Sylhet", "Tea gardens and green hills, Upashahar and Zindabazar.", "চা বাগান ও সবুজ পাহাড়, উপশহর ও জিন্দাবাজার।", 3, 30);
        await Area("coxs-bazar", "Cox's Bazar", "কক্সবাজার", "Cox's Bazar", "The longest natural sea beach, holiday homes and plots.", "দীর্ঘতম প্রাকৃতিক সমুদ্র সৈকত, হলিডে হোম ও প্লট।", 4, 40);
        await Area("khulna", "Khulna", "খুলনা", "Khulna", "Commercial hub of the south-west.", "দক্ষিণ-পশ্চিমের বাণিজ্যিক কেন্দ্র।", 5, 50);
        await Area("rajshahi", "Rajshahi", "রাজশাহী", "Rajshahi", "The silk city with calm, planned neighbourhoods.", "শান্ত ও পরিকল্পিত পাড়ার রেশম নগরী।", 6, 60);
        await context.SaveChangesAsync();

        // ---- Promotions
        var promoTitles = (await context.Promotions.IgnoreQueryFilters().Select(p => p.Title).ToListAsync()).ToHashSet();
        if (!promoTitles.Contains("Early-bird booking discount"))
            context.Promotions.Add(new Promotion
            {
                Title = "Early-bird booking discount", TitleBn = "আর্লি-বার্ড বুকিং ছাড়", Code = "EARLYBIRD5", DiscountType = "Percentage", DiscountValue = 5,
                Description = "5 percent off the booking price on Riverside Residences for the first 30 bookings.", DescriptionBn = "প্রথম ৩০টি বুকিংয়ে রিভারসাইড রেসিডেন্সেসে বুকিং মূল্যে ৫ শতাংশ ছাড়।",
                StartDate = now.AddDays(-10), EndDate = now.AddDays(50), UsageLimit = 30, UsageCount = 7, BannerImage = $"{DemoImg}promo-1.svg",
                TermsAndConditions = "Valid for new bookings only. Cannot be combined with other offers.", TermsAndConditionsBn = "শুধু নতুন বুকিংয়ের জন্য প্রযোজ্য। অন্য অফারের সঙ্গে একত্রে নয়।"
            });
        if (!promoTitles.Contains("Free home service on rent signing"))
            context.Promotions.Add(new Promotion
            {
                Title = "Free home service on rent signing", TitleBn = "ভাড়া চুক্তিতে ফ্রি হোম সার্ভিস", Code = "RENTFREE", DiscountType = "Fixed", DiscountValue = 1500,
                Description = "Sign a lease with us and get one free AC service worth BDT 1,500.", DescriptionBn = "আমাদের সঙ্গে ভাড়া চুক্তি করলে ১,৫০০ টাকার একটি এসি সার্ভিস ফ্রি।",
                StartDate = now.AddDays(-30), EndDate = now.AddDays(30), UsageLimit = 100, UsageCount = 18, BannerImage = $"{DemoImg}promo-2.svg"
            });
        if (!promoTitles.Contains("Eid special: zero processing fee"))
            context.Promotions.Add(new Promotion
            {
                Title = "Eid special: zero processing fee", TitleBn = "ঈদ বিশেষ: প্রসেসিং ফি শূন্য", Code = "EIDZERO", DiscountType = "Percentage", DiscountValue = 100, IsActive = false,
                Description = "Past campaign: instalment processing fee waived.", DescriptionBn = "অতীতের ক্যাম্পেইন: কিস্তি প্রসেসিং ফি মওকুফ।",
                StartDate = now.AddDays(-120), EndDate = now.AddDays(-90), UsageLimit = 50, UsageCount = 50
            });

        // ---- Campaigns
        var campaignNames = (await context.Campaigns.IgnoreQueryFilters().Select(c => c.Name).ToListAsync()).ToHashSet();
        void Camp(string name, string bn, string type, string status, int days, int dur, int target, int sent, int open, int click)
        {
            if (campaignNames.Contains(name)) return;
            context.Campaigns.Add(new Campaign
            {
                Name = name, NameBn = bn, Type = type, Status = status, Description = name + " for Bakkah Holding Ltd.", DescriptionBn = bn + "।",
                StartDate = now.AddDays(days), EndDate = now.AddDays(days + dur), TargetAudience = target, SentCount = sent, OpenCount = open, ClickCount = click,
                IsActive = status is "Running" or "Scheduled"
            });
        }
        Camp("Riverside launch email series", "রিভারসাইড লঞ্চ ইমেইল সিরিজ", "Email", "Running", -14, 30, 1200, 1180, 540, 163);
        Camp("Facebook: Cox's Bazar holiday homes", "ফেসবুক: কক্সবাজার হলিডে হোম", "Social", "Running", -7, 21, 15000, 9800, 0, 420);
        Camp("SMS: rent reminder and offers", "এসএমএস: ভাড়া রিমাইন্ডার ও অফার", "SMS", "Scheduled", 5, 10, 800, 0, 0, 0);
        Camp("Eid property fair", "ঈদ প্রপার্টি মেলা", "Email", "Completed", -100, 14, 2000, 1990, 880, 301);
        await context.SaveChangesAsync();
    }

    // ------------------------------------------------------------------------------------------
    // Inbox: newsletter, contacts, consults, job applications, agent application
    // ------------------------------------------------------------------------------------------

    private static async Task SeedDemoInboxAsync(ApplicationDbContext context, DemoUsers? users)
    {
        var now = DateTime.UtcNow;

        var subs = (await context.NewsletterSubscribers.IgnoreQueryFilters().Select(s => s.Email).ToListAsync()).ToHashSet();
        var sources = new[] { "footer", "homepage", "blog", "footer" };
        var names = new[] { "rafiq.islam", "tasnim.f", "anwar.h", "mehjabin.c", "salah.ahmed", "nilufar.y", "kabir.hasan", "shamima.n", "faisal.k", "ritu.das", "monir.z", "sumon.b" };
        for (var i = 0; i < names.Length; i++)
        {
            var email = $"{names[i]}@example.com";
            if (subs.Contains(email)) continue;
            var unsub = i == 10;
            context.NewsletterSubscribers.Add(new NewsletterSubscriber { Email = email, Source = sources[i % 4], IsActive = !unsub, UnsubscribedAt = unsub ? now.AddDays(-5) : null, CreatedAt = now.AddDays(-3 * (i + 1)) });
        }

        var props = await context.Properties.IgnoreQueryFilters().Where(p => p.Slug != null).ToDictionaryAsync(p => p.Slug!, p => p.Id);
        var agents = await context.Agents.IgnoreQueryFilters().Where(a => a.Slug != null).ToDictionaryAsync(a => a.Slug!, a => a.Id);
        int? Pid(string s) => props.TryGetValue(s, out var v) ? v : null;
        int? Aid(string s) => agents.TryGetValue(s, out var v) ? v : null;

        if (!await context.Contacts.IgnoreQueryFilters().AnyAsync(c => c.Email == "sumaiya.rahman@example.com"))
        {
            var replied = new Contact
            {
                Name = "Sumaiya Rahman", Email = "sumaiya.rahman@example.com", Phone = "01712345601", Subject = "Visit to Banani apartment", IsRead = true, ReadAt = now.AddDays(-4),
                Message = "I would like to visit the Banani apartment this Friday afternoon. Is 4 pm possible?", PropertyId = Pid("demo-apartment-banani"), AgentId = Aid("nusrat-jahan"), CreatedAt = now.AddDays(-5)
            };
            replied.Replies.Add(new ContactReply { IsIncoming = false, Subject = "Re: Visit to Banani apartment", Message = "Yes, 4 pm on Friday works. Our agent Nusrat will meet you at the gate.", FromName = "Bakkah Holding Ltd", FromEmail = "info@bakkahholdings.com", ToEmail = "sumaiya.rahman@example.com", MessageDate = now.AddDays(-4) });
            context.Contacts.Add(replied);
            context.Contacts.AddRange(
                new Contact { Name = "Abdullah Al Mamun", Email = "abdullah.mamun@example.com", Phone = "01812345602", Subject = "Instalment plan question", Message = "What is the minimum down payment for Riverside Residences?", CreatedAt = now.AddDays(-2) },
                new Contact { Name = "Rukhsana Parvin", Email = "rukhsana.p@example.com", Phone = "01912345603", Subject = "Rent agreement", Message = "Can you send a sample rental agreement for the Mirpur flat?", PropertyId = Pid("mirpur-flat-for-rent"), AgentId = Aid("nusrat-jahan"), CreatedAt = now.AddDays(-1) },
                new Contact { Name = "Delwar Hossain", Email = "delwar.h@example.com", Phone = "01612345604", Subject = "Office space in Chattogram", Message = "We need 2,000 sqft in Agrabad for a trading company. Is the office floor still available?", PropertyId = Pid("agrabad-office-floor"), AgentId = Aid("imran-hossain"), CreatedAt = now.AddHours(-20) },
                new Contact { Name = "Tania Sultana", Email = "tania.s@example.com", Subject = "Partnership proposal", Message = "We are an interior design studio and would like to be a service partner.", CreatedAt = now.AddDays(-9), IsRead = true, ReadAt = now.AddDays(-8) },
                new Contact { Name = "Habibur Rahman", Email = "habib.r@example.com", Phone = "01512345605", Subject = "Land title query", Message = "Do you provide title verification for a plot I found outside your listings?", CreatedAt = now.AddHours(-3) });
        }

        if (!await context.Consults.IgnoreQueryFilters().AnyAsync(c => c.Email == "shafiq.alam@example.com"))
        {
            var project = await context.Projects.IgnoreQueryFilters().Where(p => p.Slug == "bakkah-riverside-residences").Select(p => (int?)p.Id).FirstOrDefaultAsync();
            context.Consults.AddRange(
                new Consult { Name = "Shafiq Alam", Email = "shafiq.alam@example.com", Phone = "01711000101", Content = "Interested in a 3-bedroom unit at Riverside Residences. Please call me.", ProjectId = project, IpAddress = "203.0.113.10", Status = ConsultStatus.Unread, CreatedAt = now.AddHours(-6) },
                new Consult { Name = "Lipi Akter", Email = "lipi.akter@example.com", Phone = "01811000102", Content = "I want to discuss buying the Gulshan penthouse.", PropertyId = Pid("gulshan-sky-penthouse"), IpAddress = "203.0.113.11", Status = ConsultStatus.Read, CreatedAt = now.AddDays(-2) },
                new Consult { Name = "Jahid Hasan", Email = "jahid.hasan@example.com", Phone = "01911000103", Content = "Can I get a financing consultation for a Chattogram apartment?", PropertyId = Pid("khulshi-hillside-apartment"), IpAddress = "203.0.113.12", Status = ConsultStatus.Replied, CreatedAt = now.AddDays(-6) },
                new Consult { Name = "Shahana Begum", Email = "shahana.b@example.com", Phone = "01611000104", Content = "Looking for a holiday home budget BDT 1 crore in Cox's Bazar.", IpAddress = "203.0.113.13", Status = ConsultStatus.Unread, CreatedAt = now.AddDays(-1) });
        }

        var cs = await context.Careers.IgnoreQueryFilters().Select(c => new { c.Id, c.Name }).ToListAsync();
        var sales = cs.FirstOrDefault(c => c.Name.StartsWith("Sales Executive"));
        if (sales != null && !await context.JobApplications.IgnoreQueryFilters().AnyAsync(j => j.Email == "mahfuz.alam@example.com"))
        {
            context.JobApplications.AddRange(
                new JobApplication { CareerId = sales.Id, FullName = "Mahfuz Alam", Email = "mahfuz.alam@example.com", Phone = "01711000201", Gender = "Male", HighestDegree = "BBA", Institution = "University of Dhaka", ExperienceYears = 2, CurrentEmployer = "Skyline Developers", CurrentPosition = "Sales Officer", ExpectedSalary = "BDT 50,000", NoticePeriod = "30 days", Status = "Pending" },
                new JobApplication { CareerId = sales.Id, FullName = "Rehana Parvin", Email = "rehana.p@example.com", Phone = "01811000202", Gender = "Female", HighestDegree = "MBA", Institution = "North South University", ExperienceYears = 4, CurrentEmployer = "Urban Homes", CurrentPosition = "Senior Executive", ExpectedSalary = "BDT 60,000", NoticePeriod = "45 days", Status = "Pending" });
        }


        await context.SaveChangesAsync();
    }
}
