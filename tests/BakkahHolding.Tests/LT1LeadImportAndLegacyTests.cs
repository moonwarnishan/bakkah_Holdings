using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Application.Services.Leads;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Infrastructure.Data;
using BakkahHolding.Infrastructure.Services.Leads.Capture;
using BakkahHolding.Tests.Infrastructure;

namespace BakkahHolding.Tests;

/// <summary>LT1: the one place phone / email become duplicate keys. Pure unit tests (no server).</summary>
public class LT1LeadNormalizationTests
{
    [Theory]
    [InlineData("+880 1712-345678", "8801712345678")]
    [InlineData("(+88) 01712 345678", "8801712345678")]
    [InlineData("880-171-2345678", "8801712345678")]
    [InlineData("0088 01712345678", "8801712345678")]
    [InlineData("01312345678", "8801312345678")]
    [InlineData("+8801912345678", "8801912345678")]
    [InlineData("০১৭১২-৩৪৫৬৭৮", "8801712345678")]
    [InlineData("+৮৮০১৭১২৩৪৫৬৭৮", "8801712345678")]
    [InlineData("٠١٧١٢٣٤٥٦٧٨", "8801712345678")]
    [InlineData("Call me on 01712345678 please", "8801712345678")]
    [InlineData("\t 01712345678 \r\n", "8801712345678")]
    public void Bangladesh_mobile_numbers_in_any_notation_have_one_key(string input, string expected) =>
        Assert.Equal(expected, LeadNormalizer.NormalizePhone(input));

    [Theory]
    [InlineData("+1 (415) 555-2671", "14155552671")]
    [InlineData("+44 20 7946 0958", "442079460958")]
    [InlineData("0044 20 7946 0958", "442079460958")]
    [InlineData("+91 98765 43210", "919876543210")]
    public void Foreign_numbers_keep_their_own_digits(string input, string expected) =>
        Assert.Equal(expected, LeadNormalizer.NormalizePhone(input));

    [Theory]
    [InlineData("1234567")]
    [InlineData("12345678901234567")]
    [InlineData("   ")]
    [InlineData("+++")]
    [InlineData("n/a")]
    public void Numbers_that_are_too_short_too_long_or_not_numbers_have_no_key(string input) =>
        Assert.Null(LeadNormalizer.NormalizePhone(input));

    [Fact]
    public void Every_notation_of_the_same_mobile_gives_the_same_key_for_many_numbers()
    {
        var rng = new Random(20261203);
        string[] operators = { "13", "14", "15", "16", "17", "18", "19" };
        for (var i = 0; i < 200; i++)
        {
            var tail = rng.Next(0, 100_000_000).ToString("D8");
            var core = operators[rng.Next(operators.Length)] + tail;          // 10 digits, e.g. 1712345678
            var expected = "880" + core;
            var variants = new[]
            {
                "0" + core, core, "880" + core, "+880" + core, "00880" + core, "+88 0" + core, "+880 " + core.Insert(4, " "),
                "0" + core.Insert(4, "-"), "+880" + "0" + core
            };
            foreach (var v in variants) Assert.Equal(expected, LeadNormalizer.NormalizePhone(v));
        }
    }

    [Theory]
    [InlineData("  A.B@Example.COM ", "a.b@example.com")]
    [InlineData("A@X.Com\t", "a@x.com")]
    [InlineData("user+tag@x.com", "user+tag@x.com")]
    [InlineData("MIXED@Case.Co.UK", "mixed@case.co.uk")]
    public void Emails_are_trimmed_and_lower_cased(string input, string expected) =>
        Assert.Equal(expected, LeadNormalizer.NormalizeEmail(input));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("a@b")]
    [InlineData("@x.com")]
    [InlineData("a@@x.com")]
    [InlineData("a@x..com")]
    [InlineData("a@.com")]
    [InlineData("a@com.")]
    [InlineData("a b@x.com")]
    [InlineData("plain")]
    public void Malformed_emails_have_no_key(string? input) => Assert.Null(LeadNormalizer.NormalizeEmail(input));

    [Fact]
    public void An_email_longer_than_256_characters_has_no_key() =>
        Assert.Null(LeadNormalizer.NormalizeEmail(new string('a', 260) + "@x.com"));

    [Theory]
    [InlineData("=1+1")]
    [InlineData("+1")]
    [InlineData("-1")]
    [InlineData("@SUM(A1)")]
    [InlineData("\tcmd")]
    [InlineData("\rcmd")]
    public void Spreadsheet_formulas_are_neutralized(string input) => Assert.StartsWith("'", LeadNormalizer.CsvSafe(input));

    [Fact]
    public void Ordinary_cells_are_not_changed() => Assert.Equal("Rahim", LeadNormalizer.CsvSafe("Rahim"));
}

/// <summary>LT1: CSV import. Every row goes through the same create-or-merge path, so duplicates inside the file and against existing leads merge.</summary>
public class LT1LeadImportTests : IClassFixture<LT1Fixture>
{
    private readonly LT1Fixture _fx;

    public LT1LeadImportTests(LT1Fixture fx) => _fx = fx;

    private static MemoryStream Csv(string text) => new(new UTF8Encoding(false).GetBytes(text));

    private Task<LeadImportResult> ImportAsync(string csv, string defaultSource = LeadSourceCodes.CsvImport) => _fx.RunAsync(async sp =>
    {
        var svc = sp.GetRequiredService<ILeadImportExportService>();
        LeadImportPreview preview;
        using (var s = Csv(csv)) preview = await svc.PreviewAsync(s);
        using var s2 = Csv(csv);
        return await svc.ImportAsync(s2, new LeadImportColumnMap(preview.SuggestedMap), defaultSource, "lt1");
    });

    [Fact]
    public async Task Import_merges_duplicates_inside_the_file_and_against_existing_leads_and_a_second_run_creates_nothing()
    {
        var p1 = LT1Fixture.NewLocalPhone();
        var e1 = LT1Fixture.NewEmail();
        var e2 = LT1Fixture.NewEmail();
        var existingPhone = LT1Fixture.NewLocalPhone();
        var existing = await _fx.SubmitAsync(LT1Fixture.Sub(existingPhone, name: "Already Here"));

        var csv = string.Join("\r\n", new[]
        {
            "name,phone,email,message",
            $"Rahim,{p1},,hello",
            $"Rahim Again,+88{p1},{e1},again",
            $"Karim,,{e2},",
            $"Karim Two,,{e2.ToUpperInvariant()},",
            "Nobody,,,",
            "Bad,abc,,",
            $"Existing Person,+88{existingPhone},,from file"
        }) + "\r\n";

        var first = await ImportAsync(csv);
        Assert.Equal(2, first.Created);
        Assert.Equal(3, first.MergedAsDuplicate);
        Assert.Equal(2, first.Rejected);
        Assert.Equal(new[] { 6, 7 }, first.Errors.Select(e => e.RowNumber).OrderBy(n => n).ToArray());
        Assert.False(string.IsNullOrWhiteSpace(first.BatchId));

        var lead1 = Assert.Single(await _fx.LeadsByKeysAsync(p1));
        Assert.Equal(1, lead1.DuplicateCount);
        Assert.Null(lead1.NormalizedEmail);                                       // an email from a later row is never adopted as a key (kept in the history)
        Assert.Equal(first.BatchId, lead1.ImportBatchId);
        Assert.Equal(await _fx.SourceIdAsync(LeadSourceCodes.CsvImport), lead1.SourceId);
        Assert.Equal(2, (await _fx.HistoryAsync(lead1.Id)).Count);

        var lead2 = Assert.Single(await _fx.LeadsByKeysAsync(null, e2));
        Assert.Equal(1, lead2.DuplicateCount);

        var kept = Assert.Single(await _fx.LeadsByKeysAsync(existingPhone));
        Assert.Equal(existing.LeadId, kept.Id);
        Assert.Equal(1, kept.DuplicateCount);
        Assert.Equal("Already Here", kept.Name);

        var totalBefore = await _fx.RunAsync(sp => sp.GetRequiredService<ApplicationDbContext>().Leads.IgnoreQueryFilters().CountAsync());

        // the very same file again: everything usable is a duplicate now
        var second = await ImportAsync(csv);
        Assert.Equal(0, second.Created);
        Assert.Equal(5, second.MergedAsDuplicate);
        Assert.Equal(2, second.Rejected);
        Assert.Equal(totalBefore, await _fx.RunAsync(sp => sp.GetRequiredService<ApplicationDbContext>().Leads.IgnoreQueryFilters().CountAsync()));
    }

    [Fact]
    public async Task Import_uses_the_source_named_in_the_row_and_reports_an_unknown_one()
    {
        var p1 = LT1Fixture.NewLocalPhone();
        var p2 = LT1Fixture.NewLocalPhone();
        var csv = $"name,phone,source\r\nA,{p1},referral\r\nB,{p2},no-such-source\r\n";

        var result = await ImportAsync(csv);
        Assert.Equal(2, result.Created);
        Assert.Contains(result.Errors, e => e.RowNumber == 3 && e.ErrorKey == "leads.capture.err.importUnknownSource");
        Assert.Equal(await _fx.SourceIdAsync(LeadSourceCodes.Referral), Assert.Single(await _fx.LeadsByKeysAsync(p1)).SourceId);
        Assert.Equal(await _fx.SourceIdAsync(LeadSourceCodes.CsvImport), Assert.Single(await _fx.LeadsByKeysAsync(p2)).SourceId);
    }

    [Fact]
    public async Task Import_without_a_phone_or_email_column_is_refused_up_front()
    {
        var ex = await Assert.ThrowsAsync<LeadImportException>(() => _fx.RunAsync(async sp =>
        {
            var svc = sp.GetRequiredService<ILeadImportExportService>();
            using var s = Csv("name,message\r\nA,hello\r\n");
            return await svc.ImportAsync(s, new LeadImportColumnMap(new Dictionary<string, int> { ["name"] = 0, ["message"] = 1 }), LeadSourceCodes.CsvImport, "lt1");
        }));
        Assert.Equal("leads.capture.err.importNeedContact", ex.ErrorKey);
    }

    [Fact]
    public async Task Import_refuses_a_file_with_more_rows_than_the_configured_maximum_and_a_file_that_is_not_utf8()
    {
        var original = await _fx.GetSettingsCopyAsync();
        try
        {
            await _fx.ChangeSettingsAsync(s => s.ImportMaxRows = 2);
            var tooBig = $"name,phone\r\nA,{LT1Fixture.NewLocalPhone()}\r\nB,{LT1Fixture.NewLocalPhone()}\r\nC,{LT1Fixture.NewLocalPhone()}\r\n";
            var ex = await Assert.ThrowsAsync<LeadImportException>(() => ImportAsync(tooBig));
            Assert.Equal("leads.err.importTooLarge", ex.ErrorKey);
        }
        finally
        {
            await _fx.SaveSettingsAsync(original);
        }

        var bad = await Assert.ThrowsAsync<LeadImportException>(() => _fx.RunAsync(async sp =>
        {
            using var s = new MemoryStream(new byte[] { 0x6E, 0x61, 0x6D, 0x65, 0x2C, 0x70, 0x68, 0x6F, 0x6E, 0x65, 0x0A, 0xFF, 0xFE, 0xFD, 0x2C, 0x31, 0x0A });
            return await sp.GetRequiredService<ILeadImportExportService>().PreviewAsync(s);
        }));
        Assert.Equal("leads.err.invalidFile", bad.ErrorKey);
    }

    [Fact]
    public async Task Import_handles_quoted_cells_with_commas_and_new_lines_and_semicolon_files()
    {
        var p1 = LT1Fixture.NewLocalPhone();
        var p2 = LT1Fixture.NewLocalPhone();
        var comma = $"name,phone,message\r\n\"Khan, A\",{p1},\"line one\r\nline two, with comma\"\r\n";
        var semi = $"name;phone;message\r\nSemi;{p2};hello\r\n";

        Assert.Equal(1, (await ImportAsync(comma)).Created);
        Assert.Equal(1, (await ImportAsync(semi)).Created);

        var a = Assert.Single(await _fx.LeadsByKeysAsync(p1));
        Assert.Equal("Khan, A", a.Name);
        Assert.Contains("line two, with comma", a.Message);
        Assert.Equal("Semi", Assert.Single(await _fx.LeadsByKeysAsync(p2)).Name);
    }

    [Fact]
    public async Task Export_neutralizes_formulas_and_only_contains_leads_inside_the_callers_scope()
    {
        var phone = LT1Fixture.NewLocalPhone();
        var name = "=LT1" + Guid.NewGuid().ToString("N")[..8];
        var r = await _fx.SubmitAsync(LT1Fixture.Sub(phone, name: name));
        var reference = r.ReferenceNo!;

        var all = await _fx.RunAsync(sp => sp.GetRequiredService<ILeadImportExportService>().ExportAsync(new LeadSearchQuery(), LeadScope.All("lt1"), "lt1"));
        var allText = Encoding.UTF8.GetString(all);
        Assert.Contains(reference, allText);
        Assert.Contains("'" + name, allText);
        Assert.DoesNotContain("," + name, allText);                                 // never a bare formula cell

        var none = await _fx.RunAsync(sp => sp.GetRequiredService<ILeadImportExportService>().ExportAsync(new LeadSearchQuery(), LeadScope.Own("stranger"), "stranger"));
        var noneText = Encoding.UTF8.GetString(none);
        Assert.DoesNotContain(reference, noneText);
        Assert.DoesNotContain(name, noneText);

        var nothing = await _fx.RunAsync(sp => sp.GetRequiredService<ILeadImportExportService>().ExportAsync(new LeadSearchQuery(), LeadScope.None("stranger"), "stranger"));
        Assert.DoesNotContain(reference, Encoding.UTF8.GetString(nothing));
    }
}

/// <summary>LT1: the legacy Consult / Contact history becomes leads exactly once, however often the migrator runs.</summary>
public class LT1LegacyMigratorTests
{
    private static async Task<T> InScope<T>(BakkahWebFactory f, Func<IServiceProvider, Task<T>> action)
    {
        using var scope = f.Services.CreateScope();
        return await action(scope.ServiceProvider);
    }

    [Fact]
    public async Task Migration_turns_consults_and_contacts_into_leads_merges_the_same_person_and_is_idempotent()
    {
        using var f = new BakkahWebFactory();
        await f.SeedAsync();

        var p1 = LT1Fixture.NewLocalPhone();
        var e1 = LT1Fixture.NewEmail();
        var e2 = LT1Fixture.NewEmail();
        var e3 = LT1Fixture.NewEmail();
        var old = DateTime.UtcNow.AddDays(-400);
        var outId = "<out-" + Guid.NewGuid().ToString("N") + "@x.test>";
        var inId = "<in-" + Guid.NewGuid().ToString("N") + "@x.test>";

        Consult c1, c2, cBad, cDeleted;
        Contact k1, k2;
        string adminId;
        using (var scope = f.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            adminId = await db.Users.Where(u => u.IsActive).Select(u => u.Id).FirstAsync();

            c1 = new Consult { Name = "Old A", Email = e1, Phone = p1, Content = "consult one", CreatedAt = old };
            c2 = new Consult { Name = "Old A again", Email = e1.ToUpperInvariant(), Content = "consult two", CreatedAt = old.AddDays(1), Status = ConsultStatus.Replied };
            cBad = new Consult { Name = "Garbage", Email = "garbage", Content = "no usable contact", CreatedAt = old };
            cDeleted = new Consult { Name = "Deleted", Email = e3, Content = "deleted", CreatedAt = old, IsDeleted = true };
            db.Consults.AddRange(c1, c2, cBad, cDeleted);

            k1 = new Contact
            {
                Name = "Contact One", Email = e2, Subject = "Hello", Message = "contact message", CreatedAt = old,
                Replies =
                {
                    new ContactReply { IsIncoming = false, Subject = "Re: Hello", Message = "our reply", FromName = "Admin", FromEmail = "admin@x.test", ToEmail = e2,
                        RepliedByUserId = adminId, EmailMessageId = outId, MessageDate = old.AddHours(2) },
                    new ContactReply { IsIncoming = true, Subject = "Re: Re: Hello", Message = "their answer", FromName = "Contact One", FromEmail = e2, ToEmail = "admin@x.test",
                        EmailMessageId = inId, MessageDate = old.AddHours(5) }
                }
            };
            k2 = new Contact { Name = "Same Person", Email = "other-" + e1, Phone = "+88" + p1, Message = "contact from same phone", CreatedAt = old.AddDays(2) };
            db.Contacts.AddRange(k1, k2);
            await db.SaveChangesAsync();
        }

        var first = await InScope(f, sp => sp.GetRequiredService<ILeadLegacyMigrator>().MigrateAsync());
        Assert.Equal(2, first.ConsultsImported);          // c1 creates the lead; cBad (no usable contact) is imported WITHOUT contact keys
        Assert.Equal(1, first.ContactsImported);          // k1
        Assert.Equal(2, first.MergedIntoExisting);        // c2 (same email) and k2 (same phone) join c1's lead
        Assert.Equal(0, first.Skipped);                   // nothing is dropped any more

        using (var scope = f.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var phoneKey = LeadNormalizer.NormalizePhone(p1);
            var main = await db.Leads.SingleAsync(l => l.NormalizedPhone == phoneKey);
            Assert.Equal(c1.Id, main.LegacyConsultId);
            Assert.Equal(2, main.DuplicateCount);
            Assert.True(main.CreatedAt <= DateTime.UtcNow.AddDays(-399), "history keeps its original date");
            Assert.Equal(LeadSourceCodes.LegacyConsult, await db.LeadSources.Where(s => s.Id == main.SourceId).Select(s => s.Code).SingleAsync());

            var contactLead = await db.Leads.SingleAsync(l => l.LegacyContactId == k1.Id);
            Assert.Equal(e2, contactLead.NormalizedEmail);
            var acts = await db.LeadActivities.Where(a => a.LeadId == contactLead.Id).ToListAsync();
            var outbound = Assert.Single(acts, a => a.MessageId == outId);
            Assert.Equal(LeadActivityType.Email, outbound.Type);
            Assert.Equal(adminId, outbound.ActorUserId);
            var inbound = Assert.Single(acts, a => a.MessageId == inId);
            Assert.Equal(LeadActivityType.EmailInbound, inbound.Type);

            // history is not news: nobody is notified about thirteen-month-old messages
            Assert.False(await db.UserNotifications.AnyAsync(n => n.ActionUrl != null && n.ActionUrl.StartsWith("/Admin/Leads/Details/")));
            // and no SLA clock starts on historic rows
            Assert.Null(main.SlaDueAt);
            Assert.Null(contactLead.SlaDueAt);

            Assert.Equal(2, await db.Leads.CountAsync(l => l.LegacyConsultId == c1.Id || l.LegacyContactId == k1.Id));
            Assert.NotNull(await db.Leads.Where(l => l.LegacyConsultId == cBad.Id).Select(l => (int?)l.Id).SingleOrDefaultAsync());
        }

        // the old admin screens redirect to the lead that now holds the row (also for rows that were merged into another lead)
        using (var scope = f.Services.CreateScope())
        {
            var l = scope.ServiceProvider.GetRequiredService<ILeadLegacyLookup>();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var phoneKey = LeadNormalizer.NormalizePhone(p1);
            var mainId = await db.Leads.Where(x => x.NormalizedPhone == phoneKey).Select(x => x.Id).SingleAsync();
            Assert.Equal(mainId, await l.FindLeadIdByConsultAsync(c1.Id));
            Assert.Equal(mainId, await l.FindLeadIdByConsultAsync(c2.Id));
            Assert.Equal(mainId, await l.FindLeadIdByContactAsync(k2.Id));
            var badLead = await db.Leads.SingleAsync(x => x.LegacyConsultId == cBad.Id);
            Assert.Null(badLead.NormalizedPhone);
            Assert.Null(badLead.NormalizedEmail);
            Assert.Equal(badLead.Id, await l.FindLeadIdByConsultAsync(cBad.Id));
            Assert.Null(await l.FindLeadIdByConsultAsync(cDeleted.Id));
        }

        // ---- run it again (and again): nothing new
        (int leads, int acts, int history) Counts(ApplicationDbContext db) =>
            (db.Leads.IgnoreQueryFilters().Count(), db.LeadActivities.Count(), db.LeadSourceHistories.Count());
        (int, int, int) before;
        using (var scope = f.Services.CreateScope()) before = Counts(scope.ServiceProvider.GetRequiredService<ApplicationDbContext>());

        for (var i = 0; i < 2; i++)
        {
            var again = await InScope(f, sp => sp.GetRequiredService<ILeadLegacyMigrator>().MigrateAsync());
            Assert.Equal(0, again.ConsultsImported);
            Assert.Equal(0, again.ContactsImported);
            Assert.Equal(0, again.MergedIntoExisting);
        }
        using (var scope = f.Services.CreateScope()) Assert.Equal(before, Counts(scope.ServiceProvider.GetRequiredService<ApplicationDbContext>()));
    }

    [Fact]
    public async Task Rows_that_arrive_after_a_first_migration_are_picked_up_by_the_next_run_only()
    {
        using var f = new BakkahWebFactory();
        await f.SeedAsync();

        var e1 = LT1Fixture.NewEmail();
        var e2 = LT1Fixture.NewEmail();
        using (var scope = f.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.Consults.Add(new Consult { Name = "First", Email = e1, Content = "one", CreatedAt = DateTime.UtcNow.AddDays(-30) });
            await db.SaveChangesAsync();
        }
        var run1 = await InScope(f, sp => sp.GetRequiredService<ILeadLegacyMigrator>().MigrateAsync());
        Assert.Equal(1, run1.ConsultsImported);

        using (var scope = f.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.Consults.Add(new Consult { Name = "Second", Email = e2, Content = "two", CreatedAt = DateTime.UtcNow.AddDays(-20) });
            await db.SaveChangesAsync();
        }
        var run2 = await InScope(f, sp => sp.GetRequiredService<ILeadLegacyMigrator>().MigrateAsync());
        Assert.Equal(1, run2.ConsultsImported);
        var run3 = await InScope(f, sp => sp.GetRequiredService<ILeadLegacyMigrator>().MigrateAsync());
        Assert.Equal(0, run3.ConsultsImported);

        using (var scope = f.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            Assert.Equal(2, await db.Leads.CountAsync(l => l.NormalizedEmail == e1 || l.NormalizedEmail == e2));
        }
    }

    [Fact]
    public async Task Migration_does_nothing_and_loses_nothing_when_there_is_no_pipeline_yet()
    {
        using var f = new BakkahWebFactory();
        await f.SeedAsync();
        using (var scope = f.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.Consults.Add(new Consult { Name = "Waiting", Email = LT1Fixture.NewEmail(), Content = "x", CreatedAt = DateTime.UtcNow.AddDays(-3) });
            db.LeadStages.RemoveRange(await db.LeadStages.IgnoreQueryFilters().ToListAsync());
            await db.SaveChangesAsync();
        }

        var result = await InScope(f, sp => sp.GetRequiredService<ILeadLegacyMigrator>().MigrateAsync());
        Assert.Equal(new LeadLegacyMigrationResult(0, 0, 0, 0), result);

        // once the pipeline exists the same row is migrated
        using (var scope = f.Services.CreateScope())
            await BakkahHolding.Infrastructure.Services.Leads.LeadStarterSeed.SeedAsync(scope.ServiceProvider.GetRequiredService<ApplicationDbContext>());
        var later = await InScope(f, sp => sp.GetRequiredService<ILeadLegacyMigrator>().MigrateAsync());
        Assert.Equal(1, later.ConsultsImported);
    }
}
