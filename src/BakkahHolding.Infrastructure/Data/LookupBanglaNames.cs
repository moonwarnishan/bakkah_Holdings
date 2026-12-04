using Microsoft.EntityFrameworkCore;

namespace BakkahHolding.Infrastructure.Data;

/// <summary>Bangla names for the seeded property lookups. Only fills a NameBn that is still empty (admin edits win).</summary>
internal static class LookupBanglaNames
{
    private static readonly Dictionary<string, string> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Residential"] = "আবাসিক", ["Commercial"] = "বাণিজ্যিক", ["Industrial"] = "শিল্প", ["Land"] = "জমি",
        ["Agriculture"] = "কৃষি", ["Hospitality"] = "আতিথেয়তা", ["Special Properties"] = "বিশেষ সম্পত্তি", ["Investment"] = "বিনিয়োগ",
        ["Apartment"] = "অ্যাপার্টমেন্ট", ["House"] = "বাড়ি", ["Villa"] = "ভিলা", ["Duplex"] = "ডুপ্লেক্স", ["Penthouse"] = "পেন্টহাউস",
        ["Plot"] = "প্লট", ["Serviced Apartment"] = "সার্ভিসড অ্যাপার্টমেন্ট", ["Townhouse"] = "টাউনহাউস",
        ["Office"] = "অফিস", ["Shop"] = "দোকান", ["Showroom"] = "শোরুম", ["Restaurant"] = "রেস্টুরেন্ট", ["Hotel"] = "হোটেল",
        ["Medical Space"] = "মেডিকেল স্পেস", ["Co-working"] = "কো-ওয়ার্কিং",
        ["Factory"] = "কারখানা", ["Warehouse"] = "গুদাম", ["Industrial Land"] = "শিল্প জমি",
        ["Residential Plot"] = "আবাসিক প্লট", ["Commercial Plot"] = "বাণিজ্যিক প্লট", ["Agricultural Land"] = "কৃষি জমি",
        ["Industrial Plot"] = "শিল্প প্লট", ["Development Land"] = "উন্নয়নযোগ্য জমি",
        ["Farm"] = "খামার", ["Fishery"] = "মৎস্য খামার", ["Orchard"] = "বাগান", ["Poultry"] = "পোল্ট্রি", ["Dairy"] = "ডেইরি",
        ["Resort"] = "রিসোর্ট", ["Holiday Home"] = "হলিডে হোম", ["Homestay"] = "হোমস্টে",
        ["Petrol Pump"] = "পেট্রোল পাম্প", ["Hospital"] = "হাসপাতাল", ["School"] = "স্কুল", ["Community Centre"] = "কমিউনিটি সেন্টার",
        ["Sports Complex"] = "স্পোর্টস কমপ্লেক্স",
        ["Ready"] = "প্রস্তুত", ["Under Construction"] = "নির্মাণাধীন", ["Off-Plan"] = "অফ-প্ল্যান", ["Rental Investment"] = "ভাড়া বিনিয়োগ",
        ["Auction"] = "নিলাম", ["Joint Venture"] = "যৌথ উদ্যোগ",
        ["For Sale"] = "বিক্রয়ের জন্য", ["For Rent"] = "ভাড়ার জন্য", ["New Development"] = "নতুন প্রকল্প", ["Foreclosure"] = "ফোরক্লোজার"
    };

    public static async Task FillAsync(ApplicationDbContext context)
    {
        foreach (var t in await context.PropertyMainTypes.IgnoreQueryFilters().Where(x => x.NameBn == null || x.NameBn == "").ToListAsync())
            if (Names.TryGetValue(t.Name, out var bn)) t.NameBn = bn;
        foreach (var t in await context.PropertyTypes.IgnoreQueryFilters().Where(x => x.NameBn == null || x.NameBn == "").ToListAsync())
            if (Names.TryGetValue(t.Name, out var bn)) t.NameBn = bn;
        foreach (var t in await context.PropertyCategories.IgnoreQueryFilters().Where(x => x.NameBn == null || x.NameBn == "").ToListAsync())
            if (Names.TryGetValue(t.Name, out var bn)) t.NameBn = bn;
        await context.SaveChangesAsync();
    }
}
