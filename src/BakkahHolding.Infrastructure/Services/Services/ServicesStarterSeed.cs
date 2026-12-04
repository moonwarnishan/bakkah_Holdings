using Microsoft.EntityFrameworkCore;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Infrastructure.Data;

namespace BakkahHolding.Infrastructure.Services.ServiceMarketplace;

/// <summary>
/// Production starter catalog: category and service names in English and Bangla with NO prices (every item is
/// "price on request"; admins quote or set prices in Admin &gt; Services). Runs only when the catalog table has never
/// held a row, so categories an admin deletes or renames are never recreated.
/// </summary>
public static class ServicesStarterSeed
{
    public static async Task SeedAsync(ApplicationDbContext db, CancellationToken ct = default)
    {
        if (await db.ServiceCategories.IgnoreQueryFilters().AnyAsync(ct)) return;

        foreach (var (slug, en, bn, icon, descEn, descBn, items) in Definitions())
        {
            var cat = new ServiceCategory
            {
                Slug = slug, NameEn = en, NameBn = bn, Icon = icon, DescriptionEn = descEn, DescriptionBn = descBn,
                SortOrder = (db.ChangeTracker.Entries<ServiceCategory>().Count() + 1) * 10
            };
            var order = 10;
            foreach (var (iSlug, iEn, iBn, sEn, sBn) in items)
            {
                cat.Items.Add(new ServiceItem
                {
                    Slug = iSlug, NameEn = iEn, NameBn = iBn, SummaryEn = sEn, SummaryBn = sBn,
                    BasePrice = null, RequirePaymentOnRequest = false, SortOrder = order
                });
                order += 10;
            }
            db.ServiceCategories.Add(cat);
        }

        await db.SaveChangesAsync(ct);
    }

    private static (string Slug, string En, string Bn, string Icon, string DescEn, string DescBn,
        (string Slug, string En, string Bn, string SumEn, string SumBn)[] Items)[] Definitions() => new[]
    {
        ("ac-servicing", "AC Servicing", "এসি সার্ভিসিং", "snow", "Cleaning, repair and gas refill.", "পরিষ্কার, মেরামত ও গ্যাস রিফিল।",
            new[]
            {
                ("ac-general-service", "AC general service", "এসি সাধারণ সার্ভিস", "Full cleaning and inspection.", "পূর্ণ পরিষ্কার ও পরিদর্শন।"),
                ("ac-repair", "AC repair", "এসি মেরামত", "Diagnosis and repair.", "সমস্যা নির্ণয় ও মেরামত।")
            }),
        ("plumbing", "Plumbing", "প্লাম্বিং", "droplet", "Leaks, fittings and pipe work.", "লিক, ফিটিংস ও পাইপের কাজ।",
            new[]
            {
                ("leak-repair", "Leak repair", "লিক মেরামত", "Locate and fix a leak.", "লিক খুঁজে মেরামত।"),
                ("tap-fitting", "Tap and mixer fitting", "ট্যাপ ও মিক্সার ফিটিং", "Supply and fit.", "সরবরাহ ও ফিটিং।")
            }),
        ("electrical", "Electrical", "ইলেকট্রিক্যাল", "lightning-charge", "Wiring, switches, lights and fault finding.", "ওয়্যারিং, সুইচ, লাইট ও ত্রুটি নির্ণয়।",
            new[]
            {
                ("electrical-inspection", "Electrical inspection", "ইলেকট্রিক্যাল পরিদর্শন", "Safety check of wiring.", "ওয়্যারিংয়ের নিরাপত্তা পরীক্ষা।"),
                ("switch-and-light-fitting", "Switch and light fitting", "সুইচ ও লাইট ফিটিং", "Install or replace.", "স্থাপন বা পরিবর্তন।")
            }),
        ("cleaning", "Cleaning", "ক্লিনিং", "stars", "Deep cleaning for homes and offices.", "বাসা ও অফিসের ডিপ ক্লিনিং।",
            new[]
            {
                ("home-deep-cleaning", "Home deep cleaning", "বাসা ডিপ ক্লিনিং", "Kitchen, bathrooms and floors.", "রান্নাঘর, বাথরুম ও মেঝে।"),
                ("office-cleaning", "Office cleaning", "অফিস ক্লিনিং", "Scheduled or one-off.", "নির্ধারিত বা এককালীন।")
            }),
        ("painting", "Painting", "পেইন্টিং", "palette", "Interior and exterior painting.", "ইন্টেরিয়র ও এক্সটেরিয়র পেইন্টিং।",
            new[]
            {
                ("interior-painting", "Interior painting", "ইন্টেরিয়র পেইন্টিং", "Walls and ceilings.", "দেয়াল ও সিলিং।")
            })
    };
}
