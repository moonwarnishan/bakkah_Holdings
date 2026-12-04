using Microsoft.EntityFrameworkCore;
using BakkahHolding.Application.Services.Leads;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;

namespace BakkahHolding.Infrastructure.Data;

/// <summary>
/// Demo seed: leads CRM (25 leads across stages, sources, interests and scores, with tags, activities and tasks, two teams,
/// one duplicate that was merged). AI settings are deliberately NOT touched: no provider and no key is configured.
/// Lead owners and team members are the demo agent accounts and are set only when Seed:DemoPassword created them.
/// </summary>
public static partial class DataSeeder
{
    private static async Task SeedDemoLeadsAsync(ApplicationDbContext context, DemoUsers? users)
    {
        if (await context.Leads.IgnoreQueryFilters().AnyAsync(l => l.ReferenceNo == "LD-DEMO-001")) return;

        var now = DateTime.UtcNow;
        var stages = await context.LeadStages.IgnoreQueryFilters().ToDictionaryAsync(s => s.Code);
        var sources = await context.LeadSources.IgnoreQueryFilters().ToDictionaryAsync(s => s.Code);
        if (stages.Count == 0 || sources.Count == 0) return;
        var lost = await context.LeadLostReasons.IgnoreQueryFilters().OrderBy(r => r.SortOrder).ToListAsync();
        var props = await context.Properties.IgnoreQueryFilters().Where(p => p.Slug != null).ToDictionaryAsync(p => p.Slug!, p => p.Id);
        var projects = await context.Projects.IgnoreQueryFilters().Where(p => p.Slug != null).ToDictionaryAsync(p => p.Slug!, p => p.Id);
        var service = await context.ServiceItems.IgnoreQueryFilters().Where(s => s.Slug == "ac-general-service").Select(s => (int?)s.Id).FirstOrDefaultAsync();
        var bookedId = await context.Bookings.IgnoreQueryFilters().Where(b => b.ReferenceNo == "BK-DEMO-0003").Select(b => (int?)b.Id).FirstOrDefaultAsync();

        // ---- Tags and teams
        var tagDefs = new[] { ("VIP", "ভিআইপি", "danger"), ("Investor", "বিনিয়োগকারী", "primary"), ("Overseas", "প্রবাসী", "info"), ("First-time buyer", "প্রথমবার ক্রেতা", "success"), ("Cash buyer", "নগদ ক্রেতা", "warning") };
        var tags = new List<LeadTag>();
        foreach (var (en, bn, color) in tagDefs)
        {
            var t = await context.LeadTags.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.NameEn == en) ?? new LeadTag { NameEn = en, NameBn = bn, ColorToken = color };
            if (t.Id == 0) context.LeadTags.Add(t);
            tags.Add(t);
        }
        LeadTeam? salesDhaka = await context.LeadTeams.IgnoreQueryFilters().FirstOrDefaultAsync(t => t.NameEn == "Dhaka Sales");
        LeadTeam? salesCtg = await context.LeadTeams.IgnoreQueryFilters().FirstOrDefaultAsync(t => t.NameEn == "Chattogram and Sylhet Sales");
        if (salesDhaka == null)
        {
            salesDhaka = new LeadTeam { NameEn = "Dhaka Sales", NameBn = "ঢাকা বিক্রয় দল", ManagerUserId = users?.Agent1.Id };
            context.LeadTeams.Add(salesDhaka);
        }
        if (salesCtg == null)
        {
            salesCtg = new LeadTeam { NameEn = "Chattogram and Sylhet Sales", NameBn = "চট্টগ্রাম ও সিলেট বিক্রয় দল", ManagerUserId = users?.Agent2.Id };
            context.LeadTeams.Add(salesCtg);
        }
        await context.SaveChangesAsync();
        if (users != null)
        {
            if (!await context.LeadTeamMembers.AnyAsync(m => m.TeamId == salesDhaka.Id && m.UserId == users.Agent1.Id))
                context.LeadTeamMembers.Add(new LeadTeamMember { TeamId = salesDhaka.Id, UserId = users.Agent1.Id });
            if (!await context.LeadTeamMembers.AnyAsync(m => m.TeamId == salesCtg.Id && m.UserId == users.Agent2.Id))
                context.LeadTeamMembers.Add(new LeadTeamMember { TeamId = salesCtg.Id, UserId = users.Agent2.Id });
            await context.SaveChangesAsync();
        }

        // ---- Leads
        string? Owner(int o) => users == null ? null : o == 1 ? users.Agent1.Id : o == 2 ? users.Agent2.Id : null;
        var created = new List<Lead>();
        var n = 0;
        Lead L(string name, string phone, string? email, string source, LeadInterestType interest, string stage, LeadTemperature temp, int score, string? prop, string? project,
            decimal? bmin, decimal? bmax, LeadTimeline timeline, string msg, int owner, int ageDays, string? area = null, string lang = "en", params int[] tagIdx)
        {
            n++;
            var st = stages[stage];
            var closed = st.Type != LeadStageType.Open;
            var createdAt = now.AddDays(-ageDays);
            var lead = new Lead
            {
                ReferenceNo = $"LD-DEMO-{n:D3}", Name = name, Phone = phone, Email = email, NormalizedPhone = LeadNormalizer.NormalizePhone(phone), NormalizedEmail = LeadNormalizer.NormalizeEmail(email),
                PreferredLanguage = lang, SourceId = sources[source].Id, InterestType = interest, PropertyId = prop != null && props.TryGetValue(prop, out var pid) ? pid : null,
                ProjectId = project != null && projects.TryGetValue(project, out var jid) ? jid : null, ServiceItemId = interest == LeadInterestType.Service ? service : null,
                BudgetMin = bmin, BudgetMax = bmax, PreferredArea = area, Timeline = timeline, Message = msg, ExpectedValue = bmax, OwnerUserId = Owner(owner),
                TeamId = owner == 1 ? salesDhaka!.Id : owner == 2 ? salesCtg!.Id : null, StageId = st.Id, StageEnteredAt = createdAt.AddDays(Math.Min(ageDays, 1)), IsClosed = closed,
                ClosedAt = closed ? now.AddDays(-Math.Max(0, ageDays - 3)) : null, Temperature = temp, Score = score, CreatedAt = createdAt, LastActivityAt = now.AddDays(-Math.Min(ageDays, n % 6)),
                FirstResponseAt = stage == LeadStageCodes.New ? null : createdAt.AddHours(2), SlaDueAt = createdAt.AddHours(4),
                NextFollowUpAt = closed ? null : now.AddDays((n % 5) - 1), ConsentGiven = true, ConsentAt = createdAt, FormKey = source.StartsWith("website") ? source : null,
                LandingPage = source.StartsWith("website") ? "/Property" : null, UtmSource = n % 4 == 0 ? "facebook" : n % 5 == 0 ? "google" : null, UtmMedium = n % 4 == 0 ? "social" : n % 5 == 0 ? "cpc" : null,
                UtmCampaign = n % 4 == 0 ? "coxs-bazar-holiday" : n % 5 == 0 ? "riverside-launch" : null
            };
            foreach (var i in tagIdx) lead.TagMaps.Add(new LeadTagMap { Tag = tags[i] });
            created.Add(lead);
            context.Leads.Add(lead);
            return lead;
        }

        const string W = LeadSourceCodes.WebsiteProperty;
        var buy = LeadInterestType.BuyProperty; var rentI = LeadInterestType.RentProperty; var proj = LeadInterestType.Project;
        L("Sumaiya Rahman", "01712345601", "sumaiya.rahman@example.com", W, buy, LeadStageCodes.SiteVisit, LeadTemperature.Hot, 82, "demo-apartment-banani", null, 11000000, 13000000, LeadTimeline.WithinOneMonth, "I would like to visit this Friday.", 1, 5, "Banani", "en", 3);
        L("Shafiq Alam", "01711000101", "shafiq.alam@example.com", LeadSourceCodes.WebsiteProject, proj, LeadStageCodes.New, LeadTemperature.Warm, 55, null, "bakkah-riverside-residences", 9000000, 14000000, LeadTimeline.OneToThreeMonths, "Interested in a 3-bedroom unit.", 1, 0, "Purbachal");
        L("Lipi Akter", "01811000102", "lipi.akter@example.com", W, buy, LeadStageCodes.Contacted, LeadTemperature.Hot, 78, "gulshan-sky-penthouse", null, 60000000, 70000000, LeadTimeline.OneToThreeMonths, "Discuss buying the penthouse.", 1, 2, "Gulshan", "en", 0, 4);
        L("Jahid Hasan", "01911000103", "jahid.hasan@example.com", W, buy, LeadStageCodes.Qualified, LeadTemperature.Warm, 64, "khulshi-hillside-apartment", null, 7500000, 9000000, LeadTimeline.OneToThreeMonths, "Financing consultation needed.", 2, 6, "Khulshi", "bn", 3);
        L("Shahana Begum", "01611000104", "shahana.b@example.com", LeadSourceCodes.WebsiteContact, buy, LeadStageCodes.New, LeadTemperature.Warm, 48, "coxs-bazar-sea-view-apartment", null, 8000000, 11000000, LeadTimeline.ThreeToSixMonths, "Holiday home budget BDT 1 crore.", 0, 1, "Cox's Bazar");
        L("Delwar Hossain", "01612345604", "delwar.h@example.com", W, rentI, LeadStageCodes.Negotiation, LeadTemperature.Hot, 88, "agrabad-office-floor", null, 100000, 130000, LeadTimeline.Immediate, "Need 2,000 sqft in Agrabad.", 2, 8, "Agrabad");
        L("Rukhsana Parvin", "01912345603", "rukhsana.p@example.com", W, rentI, LeadStageCodes.Contacted, LeadTemperature.Warm, 52, "mirpur-flat-for-rent", null, 25000, 30000, LeadTimeline.WithinOneMonth, "Please send a sample agreement.", 1, 3, "Mirpur", "bn", 3);
        L("Mahmudul Karim", "01811000003", "demo.customer3@bakkahholdings.com", W, buy, LeadStageCodes.Won, LeadTemperature.Hot, 95, "dhanmondi-family-flat", null, 9000000, 10000000, LeadTimeline.Immediate, "Ready to book this week.", 1, 50, "Dhanmondi", "en", 3).ConvertedBookingId = bookedId;
        L("Tasnim Ferdous", "01733000010", "tasnim.f@example.com", LeadSourceCodes.Referral, buy, LeadStageCodes.Won, LeadTemperature.Hot, 91, "khulshi-hillside-apartment", null, 8000000, 8500000, LeadTimeline.Immediate, "Referred by a friend.", 2, 60, "Khulshi", "en", 0);
        L("Anwar Hossain", "01733000011", "anwar.h@example.com", LeadSourceCodes.Phone, rentI, LeadStageCodes.Won, LeadTemperature.Warm, 70, "sylhet-zindabazar-flat-rent", null, 20000, 23000, LeadTimeline.WithinOneMonth, "Called the hotline for a rental.", 2, 45, "Sylhet");
        var l11 = L("Kabir Hasan", "01733000012", "kabir.hasan@example.com", W, buy, LeadStageCodes.Lost, LeadTemperature.Cold, 30, "bashundhara-duplex-house", null, 15000000, 20000000, LeadTimeline.SixPlusMonths, "Budget lower than the asking price.", 1, 35, "Bashundhara", "en");
        l11.LostReasonId = lost.ElementAtOrDefault(4)?.Id; l11.LostNote = "Budget was well below the asking price.";
        var l12 = L("Ritu Das", "01733000013", "ritu.das@example.com", LeadSourceCodes.WebsiteContact, buy, LeadStageCodes.Lost, LeadTemperature.Cold, 22, null, null, null, null, LeadTimeline.Unknown, "Just browsing.", 0, 28);
        l12.LostReasonId = lost.ElementAtOrDefault(3)?.Id; l12.LostNote = "No response after three attempts.";
        var l13 = L("Spam Test Bot", "01733000014", "bot123@example.net", LeadSourceCodes.WebsiteContact, LeadInterestType.General, LeadStageCodes.Lost, LeadTemperature.Cold, 0, null, null, null, null, LeadTimeline.Unknown, "Buy cheap followers", 0, 20);
        l13.LostReasonId = lost.ElementAtOrDefault(6)?.Id;
        L("Monir Zaman", "01733000015", "monir.z@example.com", LeadSourceCodes.Newsletter, LeadInterestType.Newsletter, LeadStageCodes.New, LeadTemperature.Cold, 15, null, null, null, null, LeadTimeline.Unknown, "Subscribed to the newsletter.", 0, 4);
        L("Farida Yasmin", "01733000016", null, LeadSourceCodes.WalkIn, buy, LeadStageCodes.Qualified, LeadTemperature.Warm, 60, "dhanmondi-family-flat", null, 8000000, 10500000, LeadTimeline.OneToThreeMonths, "Walked into the Gulshan office.", 1, 7, "Dhanmondi", "bn");
        L("Zakir Hossain (UK)", "+447700900123", "zakir.uk@example.com", LeadSourceCodes.WebsiteProject, proj, LeadStageCodes.Qualified, LeadTemperature.Hot, 85, null, "bakkah-sea-pearl-tower", 15000000, 25000000, LeadTimeline.ThreeToSixMonths, "Looking from the UK for a holiday-home investment.", 2, 9, "Cox's Bazar", "en", 1, 2);
        L("Nazmul Haque", "01733000018", "nazmul.haque@example.com", LeadSourceCodes.CsvImport, buy, LeadStageCodes.Contacted, LeadTemperature.Cold, 35, null, null, 5000000, 8000000, LeadTimeline.SixPlusMonths, "Imported from an expo visitor list.", 0, 12);
        L("Shirina Akhter", "01733000019", "shirina.a@example.com", LeadSourceCodes.Email, rentI, LeadStageCodes.New, LeadTemperature.Warm, 50, "bashundhara-flat-for-rent", null, 40000, 50000, LeadTimeline.WithinOneMonth, "Emailed asking for viewing times.", 1, 1, "Bashundhara");
        L("Hasan Mahmud", "01733000020", "hasan.mahmud@example.com", LeadSourceCodes.WebsiteBooking, buy, LeadStageCodes.Negotiation, LeadTemperature.Hot, 90, "bashundhara-duplex-house", null, 26000000, 29000000, LeadTimeline.WithinOneMonth, "Started a booking and wants a discount.", 1, 11, "Bashundhara", "en", 4);
        L("Moushumi Khan", "01733000021", "moushumi.k@example.com", LeadSourceCodes.WebsiteService, LeadInterestType.Service, LeadStageCodes.Contacted, LeadTemperature.Warm, 45, null, null, null, null, LeadTimeline.Immediate, "AC service request.", 0, 2);
        L("Alamgir Kabir", "01733000022", "alamgir.k@example.com", LeadSourceCodes.Manual, LeadInterestType.Consultation, LeadStageCodes.SiteVisit, LeadTemperature.Warm, 68, "sylhet-upashahar-villa", null, 28000000, 34000000, LeadTimeline.OneToThreeMonths, "Added by sales after a phone discussion.", 2, 14, "Sylhet", "en", 0);
        L("Nasima Begum", "01733000023", "nasima.b@example.com", LeadSourceCodes.Referral, rentI, LeadStageCodes.Qualified, LeadTemperature.Warm, 58, "sylhet-zindabazar-flat-rent", null, 18000, 24000, LeadTimeline.WithinOneMonth, "Referred by Anwar Hossain.", 2, 6, "Sylhet", "bn");
        L("Tariq Aziz", "01733000024", "tariq.aziz@example.com", LeadSourceCodes.LegacyConsult, buy, LeadStageCodes.Contacted, LeadTemperature.Cold, 28, null, null, null, null, LeadTimeline.Unknown, "Migrated from the old consult form.", 0, 70);
        var primary = L("Karim Uddin", "01733000025", "karim.uddin@example.com", W, buy, LeadStageCodes.Qualified, LeadTemperature.Warm, 62, "khulna-shop-for-sale", null, 12000000, 15000000, LeadTimeline.OneToThreeMonths, "Interested in the Khulna shop.", 2, 10, "Khulna");
        primary.DuplicateCount = 1;
        await context.SaveChangesAsync();

        // The same person submitted again with another phone format: merged into the primary lead (key stays, marked merged).
        var dup = L("Karim Uddin", "+880 1733-000025", "karim.uddin@example.com", LeadSourceCodes.WebsiteContact, LeadInterestType.General, LeadStageCodes.New, LeadTemperature.Cold, 20, null, null, null, null, LeadTimeline.Unknown, "Second submission from the contact form.", 0, 4);
        dup.MergedIntoLeadId = primary.Id; dup.MergedAt = now.AddDays(-3); dup.NextFollowUpAt = null; dup.OwnerUserId = null; dup.TeamId = null;
        await context.SaveChangesAsync();

        // ---- Source history, activities and tasks
        foreach (var lead in created)
        {
            context.LeadSourceHistories.Add(new LeadSourceHistory { LeadId = lead.Id, SourceId = lead.SourceId, FormKey = lead.FormKey, IsInitial = true, InterestType = lead.InterestType, PropertyId = lead.PropertyId, ProjectId = lead.ProjectId, ServiceItemId = lead.ServiceItemId, Message = lead.Message, SubmittedAt = lead.CreatedAt });
            context.LeadConsents.Add(new LeadConsent { LeadId = lead.Id, Purpose = LeadConsentPurpose.Contact, ConsentText = "I agree to be contacted about my enquiry.", TextVersion = "1", Language = lead.PreferredLanguage, GivenAt = lead.CreatedAt });
            context.LeadActivities.Add(new LeadActivity { LeadId = lead.Id, Type = LeadActivityType.Created, Title = "Lead created", IsSystem = true, OccurredAt = lead.CreatedAt, CreatedAt = lead.CreatedAt });

            var order = stages.Values.OrderBy(s => s.SortOrder).ToList();
            var cur = order.First(s => s.Id == lead.StageId);
            if (cur.Code != LeadStageCodes.New)
            {
                var from = order.First(s => s.Code == LeadStageCodes.New);
                context.LeadActivities.Add(new LeadActivity { LeadId = lead.Id, Type = LeadActivityType.Call, Direction = LeadActivityDirection.Outbound, Title = "Intro call", Body = "Spoke about requirements and budget.", DurationMinutes = 8, ActorUserId = lead.OwnerUserId, ActorName = "Sales team", OccurredAt = lead.CreatedAt.AddHours(2), CreatedAt = lead.CreatedAt.AddHours(2) });
                context.LeadActivities.Add(new LeadActivity { LeadId = lead.Id, Type = LeadActivityType.StageChanged, Title = $"Stage: {from.NameEn} to {cur.NameEn}", FromStageId = from.Id, ToStageId = cur.Id, IsSystem = true, ActorUserId = lead.OwnerUserId, OccurredAt = lead.StageEnteredAt, CreatedAt = lead.StageEnteredAt });
            }
            if (lead.OwnerUserId != null)
                context.LeadActivities.Add(new LeadActivity { LeadId = lead.Id, Type = LeadActivityType.Assigned, Title = "Assigned to sales owner", IsSystem = true, ActorUserId = lead.OwnerUserId, OccurredAt = lead.CreatedAt.AddMinutes(10), CreatedAt = lead.CreatedAt.AddMinutes(10) });
            if (cur.Code is LeadStageCodes.SiteVisit or LeadStageCodes.Negotiation)
                context.LeadActivities.Add(new LeadActivity { LeadId = lead.Id, Type = LeadActivityType.SiteVisit, Title = "Site visit completed", Body = "Customer liked the unit and asked about the payment schedule.", ActorUserId = lead.OwnerUserId, OccurredAt = lead.CreatedAt.AddDays(2), CreatedAt = lead.CreatedAt.AddDays(2) });
            if (cur.Code == LeadStageCodes.Won)
                context.LeadActivities.Add(new LeadActivity { LeadId = lead.Id, Type = LeadActivityType.Converted, Title = "Lead won", IsSystem = true, OccurredAt = lead.ClosedAt ?? now, CreatedAt = lead.ClosedAt ?? now });
            if (lead.Id == primary.Id)
                context.LeadActivities.Add(new LeadActivity { LeadId = lead.Id, Type = LeadActivityType.DuplicateMerged, Title = "Duplicate submission merged", Body = "A second contact-form submission with the same email was merged into this lead.", IsSystem = true, OccurredAt = now.AddDays(-3), CreatedAt = now.AddDays(-3) });
            if (lead.Temperature == LeadTemperature.Hot && lead.Id % 2 == 0)
                context.LeadActivities.Add(new LeadActivity { LeadId = lead.Id, Type = LeadActivityType.WhatsAppManual, Direction = LeadActivityDirection.Outbound, Title = "WhatsApp: brochure sent", OccurredAt = now.AddDays(-1), CreatedAt = now.AddDays(-1) });
        }

        var assignee = users?.Agent1.Id;
        if (assignee != null)
        {
            var open = created.Where(l => !l.IsClosed && l.MergedIntoLeadId == null).ToList();
            for (var i = 0; i < open.Count; i++)
            {
                var l = open[i];
                var to = l.OwnerUserId ?? assignee;
                var kind = i % 3 == 0 ? LeadTaskType.Call : i % 3 == 1 ? LeadTaskType.SiteVisit : LeadTaskType.FollowUp;
                var status = i % 5 == 4 ? LeadTaskStatus.Done : LeadTaskStatus.Open;
                var due = i % 4 == 0 ? now.AddDays(-2) : now.AddDays(1 + i % 4); // every 4th open task is overdue
                context.LeadTasks.Add(new LeadTask
                {
                    LeadId = l.Id, Title = kind == LeadTaskType.Call ? "Call to confirm requirements" : kind == LeadTaskType.SiteVisit ? "Arrange site visit" : "Send brochure and price list",
                    Type = kind, Priority = l.Temperature == LeadTemperature.Hot ? LeadTaskPriority.High : LeadTaskPriority.Normal, Status = status, DueAt = due, AssignedToUserId = to, CreatedByUserId = to,
                    ReminderMinutesBefore = 60, CompletedAt = status == LeadTaskStatus.Done ? now.AddDays(-1) : null, CompletedByUserId = status == LeadTaskStatus.Done ? to : null,
                    OutcomeNote = status == LeadTaskStatus.Done ? "Done, customer was happy." : null, CreatedAt = now.AddDays(-3)
                });
            }
        }

        await context.SaveChangesAsync();
    }
}
