using Microsoft.EntityFrameworkCore;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Infrastructure.Data;

namespace BakkahHolding.Infrastructure.Services.Leads;

/// <summary>
/// Seeds the default lead pipeline: stages, sources and lost reasons. Idempotent: stages and lost reasons are seeded only when
/// none exist (including soft-deleted rows, so an admin who deleted one never sees it come back); sources are added by code when
/// missing. Admins own all of it afterwards. No tags, rules, teams or score rules are seeded (they are business configuration).
/// </summary>
public static class LeadStarterSeed
{
    public static async Task SeedAsync(ApplicationDbContext db, CancellationToken ct = default)
    {
        if (!await db.LeadStages.IgnoreQueryFilters().AnyAsync(ct))
        {
            var order = 10;
            LeadStage S(string code, string en, string bn, LeadStageType type, string color, int prob, bool isDefault = false) => new()
            {
                Code = code, NameEn = en, NameBn = bn, Type = type, ColorToken = color, WinProbability = prob,
                IsDefault = isDefault, IsSystem = true, IsActive = true, SortOrder = order += 10
            };
            db.LeadStages.AddRange(
                S(LeadStageCodes.New, "New", "নতুন", LeadStageType.Open, "info", 10, true),
                S(LeadStageCodes.Contacted, "Contacted", "যোগাযোগ করা হয়েছে", LeadStageType.Open, "info", 20),
                S(LeadStageCodes.Qualified, "Qualified", "যোগ্য", LeadStageType.Open, "primary", 40),
                S(LeadStageCodes.SiteVisit, "Site Visit", "সাইট ভিজিট", LeadStageType.Open, "warning", 60),
                S(LeadStageCodes.Negotiation, "Negotiation", "দর কষাকষি", LeadStageType.Open, "warning", 80),
                S(LeadStageCodes.Won, "Won", "সফল", LeadStageType.Won, "success", 100),
                S(LeadStageCodes.Lost, "Lost", "হারানো", LeadStageType.Lost, "danger", 0));
        }

        var existingSources = (await db.LeadSources.IgnoreQueryFilters().Select(s => s.Code).ToListAsync(ct)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var sort = 0;
        void Src(string code, string en, string bn, LeadSourceKind kind)
        {
            sort += 10;
            if (existingSources.Contains(code)) return;
            db.LeadSources.Add(new LeadSource { Code = code, NameEn = en, NameBn = bn, Kind = kind, IsSystem = true, IsActive = true, SortOrder = sort });
        }
        Src(LeadSourceCodes.WebsiteProperty, "Website: property inquiry", "ওয়েবসাইট: প্রপার্টি অনুসন্ধান", LeadSourceKind.Website);
        Src(LeadSourceCodes.WebsiteProject, "Website: project inquiry", "ওয়েবসাইট: প্রকল্প অনুসন্ধান", LeadSourceKind.Website);
        Src(LeadSourceCodes.WebsiteContact, "Website: contact form", "ওয়েবসাইট: যোগাযোগ ফর্ম", LeadSourceKind.Website);
        Src(LeadSourceCodes.WebsiteService, "Website: service request", "ওয়েবসাইট: সেবার অনুরোধ", LeadSourceKind.Website);
        Src(LeadSourceCodes.WebsiteBooking, "Website: booking started", "ওয়েবসাইট: বুকিং শুরু", LeadSourceKind.Website);
        Src(LeadSourceCodes.Newsletter, "Newsletter signup", "নিউজলেটার সাইনআপ", LeadSourceKind.Newsletter);
        Src(LeadSourceCodes.Phone, "Phone call", "ফোন কল", LeadSourceKind.Phone);
        Src(LeadSourceCodes.WalkIn, "Walk-in", "সরাসরি আগমন", LeadSourceKind.WalkIn);
        Src(LeadSourceCodes.Manual, "Manual entry", "ম্যানুয়াল এন্ট্রি", LeadSourceKind.Manual);
        Src(LeadSourceCodes.CsvImport, "CSV import", "সিএসভি ইমপোর্ট", LeadSourceKind.CsvImport);
        Src(LeadSourceCodes.Referral, "Referral", "রেফারেল", LeadSourceKind.Referral);
        Src(LeadSourceCodes.Email, "Email", "ইমেইল", LeadSourceKind.Email);
        Src(LeadSourceCodes.LegacyConsult, "Legacy consultation", "পুরনো পরামর্শ অনুরোধ", LeadSourceKind.Website);
        Src(LeadSourceCodes.LegacyContact, "Legacy contact message", "পুরনো যোগাযোগ বার্তা", LeadSourceKind.Website);

        if (!await db.LeadLostReasons.IgnoreQueryFilters().AnyAsync(ct))
        {
            var i = 0;
            LeadLostReason R(string en, string bn) => new() { NameEn = en, NameBn = bn, SortOrder = i += 10, IsActive = true };
            db.LeadLostReasons.AddRange(
                R("Price too high", "মূল্য বেশি"),
                R("Chose a competitor", "প্রতিযোগীকে বেছে নিয়েছে"),
                R("No longer interested", "আর আগ্রহী নয়"),
                R("No response", "সাড়া পাওয়া যায়নি"),
                R("Budget mismatch", "বাজেট মেলেনি"),
                R("Location not suitable", "অবস্থান উপযুক্ত নয়"),
                R("Invalid or spam", "অবৈধ বা স্প্যাম"),
                R("Other", "অন্যান্য"));
        }

        if (db.ChangeTracker.HasChanges()) await db.SaveChangesAsync(ct);
    }
}
