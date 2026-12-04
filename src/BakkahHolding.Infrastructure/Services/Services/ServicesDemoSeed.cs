using Microsoft.EntityFrameworkCore;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Infrastructure.Data;

namespace BakkahHolding.Infrastructure.Services.ServiceMarketplace;

/// <summary>
/// M6: demo catalog (AC Servicing, Plumbing, Electrical, Cleaning, Painting). Idempotent: only adds categories and
/// items whose slug is missing. Never called in production; DataSeeder.Demo.cs calls it when Seed:Demo is true.
/// </summary>
public static class ServicesDemoSeed
{
    public static async Task SeedAsync(ApplicationDbContext db, CancellationToken ct = default)
    {
        var existingCategories = await db.ServiceCategories.IgnoreQueryFilters().Select(c => c.Slug).ToListAsync(ct);

        foreach (var def in Definitions())
        {
            if (existingCategories.Contains(def.Slug)) continue;
            var cat = new ServiceCategory
            {
                Slug = def.Slug, NameEn = def.NameEn, NameBn = def.NameBn, Icon = def.Icon, SortOrder = def.Sort,
                DescriptionEn = def.DescEn, DescriptionBn = def.DescBn
            };
            var order = 10;
            foreach (var i in def.Items)
            {
                cat.Items.Add(new ServiceItem
                {
                    Slug = i.Slug, NameEn = i.NameEn, NameBn = i.NameBn, SummaryEn = i.SummaryEn, SummaryBn = i.SummaryBn,
                    BasePrice = i.Price, PriceUnitEn = i.Price.HasValue ? i.UnitEn : null, PriceUnitBn = i.Price.HasValue ? i.UnitBn : null,
                    RequirePaymentOnRequest = i.PayOnline && i.Price.HasValue,
                    DurationEn = i.DurationEn, DurationBn = i.DurationBn,
                    IsFeatured = i.Featured, SortOrder = order
                });
                order += 10;
            }
            db.ServiceCategories.Add(cat);
        }

        await db.SaveChangesAsync(ct);
    }

    private sealed record ItemDef(
        string Slug, string NameEn, string NameBn, string SummaryEn, string SummaryBn, decimal? Price,
        string UnitEn, string UnitBn, string DurationEn, string DurationBn, bool PayOnline = false, bool Featured = false);

    private sealed record CategoryDef(
        string Slug, string NameEn, string NameBn, string Icon, int Sort, string DescEn, string DescBn, ItemDef[] Items);

    private static CategoryDef[] Definitions() => new[]
    {
        new CategoryDef("ac-servicing", "AC Servicing", "এসি সার্ভিসিং", "snow", 10,
            "Cleaning, repair and gas refill for split and window units.", "স্প্লিট ও উইন্ডো এসির পরিষ্কার, মেরামত ও গ্যাস রিফিল।",
            new[]
            {
                new ItemDef("ac-general-service", "AC general service", "এসি সাধারণ সার্ভিস", "Full cleaning and inspection.", "পূর্ণ পরিষ্কার ও পরিদর্শন।",
                    1500m, "per unit", "প্রতি ইউনিট", "1-2 hours", "১-২ ঘণ্টা", PayOnline: true, Featured: true),
                new ItemDef("ac-gas-refill", "AC gas refill", "এসি গ্যাস রিফিল", "Gas top-up with leak check. Final price after inspection.", "লিক পরীক্ষাসহ গ্যাস রিফিল। চূড়ান্ত মূল্য পরিদর্শনের পর।",
                    2500m, "starting from", "শুরু", "1-2 hours", "১-২ ঘণ্টা"),
                new ItemDef("ac-repair", "AC repair", "এসি মেরামত", "Diagnosis and repair. Price on request.", "সমস্যা নির্ণয় ও মেরামত। মূল্য অনুরোধে।",
                    null, "", "", "Varies", "পরিবর্তনশীল")
            }),
        new CategoryDef("plumbing", "Plumbing", "প্লাম্বিং", "droplet", 20,
            "Leaks, fittings and pipe work.", "লিক, ফিটিংস ও পাইপের কাজ।",
            new[]
            {
                new ItemDef("leak-repair", "Leak repair", "লিক মেরামত", "Locate and fix a leak. Price on request.", "লিক খুঁজে মেরামত। মূল্য অনুরোধে।",
                    null, "", "", "1-3 hours", "১-৩ ঘণ্টা", Featured: true),
                new ItemDef("tap-fitting", "Tap and mixer fitting", "ট্যাপ ও মিক্সার ফিটিং", "Supply-and-fit or fit only.", "সরবরাহসহ বা শুধু ফিটিং।",
                    800m, "per fitting", "প্রতি ফিটিং", "1 hour", "১ ঘণ্টা", PayOnline: true)
            }),
        new CategoryDef("electrical", "Electrical", "ইলেকট্রিক্যাল", "lightning-charge", 30,
            "Wiring, switches, lights and fault finding.", "ওয়্যারিং, সুইচ, লাইট ও ত্রুটি নির্ণয়।",
            new[]
            {
                new ItemDef("electrical-inspection", "Electrical inspection", "ইলেকট্রিক্যাল পরিদর্শন", "Safety check of wiring and main board.", "ওয়্যারিং ও মেইন বোর্ডের নিরাপত্তা পরীক্ষা।",
                    1200m, "per visit", "প্রতি ভিজিট", "1-2 hours", "১-২ ঘণ্টা", PayOnline: true, Featured: true),
                new ItemDef("switch-and-light-fitting", "Switch and light fitting", "সুইচ ও লাইট ফিটিং", "Install or replace switches and lights.", "সুইচ ও লাইট স্থাপন বা পরিবর্তন।",
                    null, "", "", "Varies", "পরিবর্তনশীল")
            }),
        new CategoryDef("cleaning", "Cleaning", "ক্লিনিং", "stars", 40,
            "Deep cleaning for homes and offices.", "বাসা ও অফিসের ডিপ ক্লিনিং।",
            new[]
            {
                new ItemDef("home-deep-cleaning", "Home deep cleaning", "বাসা ডিপ ক্লিনিং", "Kitchen, bathrooms, floors and windows.", "রান্নাঘর, বাথরুম, মেঝে ও জানালা।",
                    4500m, "starting from", "শুরু", "4-6 hours", "৪-৬ ঘণ্টা", Featured: true),
                new ItemDef("office-cleaning", "Office cleaning", "অফিস ক্লিনিং", "Scheduled or one-off office cleaning.", "নির্ধারিত বা এককালীন অফিস ক্লিনিং।",
                    null, "", "", "Varies", "পরিবর্তনশীল")
            }),
        new CategoryDef("painting", "Painting", "পেইন্টিং", "palette", 50,
            "Interior and exterior painting.", "ইন্টেরিয়র ও এক্সটেরিয়র পেইন্টিং।",
            new[]
            {
                new ItemDef("interior-painting", "Interior painting", "ইন্টেরিয়র পেইন্টিং", "Walls and ceilings. Quote after site visit.", "দেয়াল ও সিলিং। সাইট ভিজিটের পর কোট।",
                    null, "", "", "Per room", "প্রতি রুম", Featured: true),
                new ItemDef("touch-up-painting", "Touch-up painting", "টাচ-আপ পেইন্টিং", "Small repairs and spot painting.", "ছোট মেরামত ও স্পট পেইন্টিং।",
                    2000m, "starting from", "শুরু", "2-4 hours", "২-৪ ঘণ্টা")
            })
    };
}
