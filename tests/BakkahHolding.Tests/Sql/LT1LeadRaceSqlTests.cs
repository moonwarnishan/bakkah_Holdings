using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Application.Services.Leads;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Infrastructure.Data;

namespace BakkahHolding.Tests.Sql;

/// <summary>
/// LT1 (SQL Server): duplicate handling under real concurrency and the filtered unique indexes that back it. Uses only the throwaway
/// database of <see cref="SqlAppFixture"/> (skipped when the test SQL Server is unreachable).
/// </summary>
public class LT1LeadRaceSqlTests : IClassFixture<SqlAppFixture>
{
    private readonly SqlAppFixture _fx;

    public LT1LeadRaceSqlTests(SqlAppFixture fx) => _fx = fx;

    private static string Phone() => LT1Fixture.NewLocalPhone();
    private static string Email() => LT1Fixture.NewEmail();

    private async Task PrepareAsync()
    {
        await _fx.SeedAsync();
        // warm-up (builds the model, caches the settings) so the race below is about the database, not about start-up cost
        using var scope = _fx.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<ILeadService>().CreateOrMergeAsync(LT1Fixture.Sub(Phone()));
    }

    private async Task<LeadSubmitResult[]> RaceAsync(IReadOnlyList<LeadSubmission> submissions)
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tasks = submissions.Select(s => Task.Run(async () =>
        {
            await gate.Task;
            using var scope = _fx.Services.CreateScope();
            return await scope.ServiceProvider.GetRequiredService<ILeadService>().CreateOrMergeAsync(s);
        })).ToArray();
        await Task.Delay(300);
        gate.SetResult();
        return await Task.WhenAll(tasks);
    }

    private async Task<List<Lead>> LeadsByKeysAsync(string? phone, string? email = null)
    {
        await using var ctx = _fx.NewContext();
        var p = LeadNormalizer.NormalizePhone(phone);
        var e = LeadNormalizer.NormalizeEmail(email);
        return await ctx.Leads.IgnoreQueryFilters().AsNoTracking()
            .Where(l => (p != null && l.NormalizedPhone == p) || (e != null && l.NormalizedEmail == e)).OrderBy(l => l.Id).ToListAsync();
    }

    private static string[] PhoneNotations(string local, int count)
    {
        var all = new[]
        {
            local, "+88" + local, "88" + local, "0088" + local, local.Insert(5, "-"),
            "+880 " + local.Substring(1, 4) + " " + local.Substring(5), local.Substring(1), local.Insert(3, " ")
        };
        return Enumerable.Range(0, count).Select(i => all[i % all.Length]).ToArray();
    }

    // ------------------------------------------------------------------ the race itself

    [SqlFact]
    public async Task Concurrent_submissions_with_the_same_phone_create_exactly_one_lead()
    {
        await PrepareAsync();
        for (var round = 0; round < 3; round++)
        {
            var local = Phone();
            var results = await RaceAsync(PhoneNotations(local, 8).Select(p => LT1Fixture.Sub(p, message: "race " + round)).ToList());

            var leads = await LeadsByKeysAsync(local);
            Assert.Single(leads);
            Assert.Equal(1, results.Count(r => r.Outcome == LeadSubmitOutcome.Created));
            Assert.DoesNotContain(results, r => r.Outcome == LeadSubmitOutcome.CreatedLinkedToPrevious);
            Assert.All(results.Where(r => r.Success), r => Assert.Equal(leads[0].Id, r.LeadId));
        }
    }

    [SqlFact]
    public async Task Concurrent_submissions_with_the_same_email_create_exactly_one_lead()
    {
        await PrepareAsync();
        var email = Email();
        var variants = new[] { email, email.ToUpperInvariant(), " " + email, email + " ", email, email.ToUpperInvariant() };
        var results = await RaceAsync(variants.Select(e => LT1Fixture.Sub(email: e)).ToList());

        var lead = Assert.Single(await LeadsByKeysAsync(null, email));
        Assert.Equal(1, results.Count(r => r.Outcome == LeadSubmitOutcome.Created));
        Assert.All(results.Where(r => r.Success), r => Assert.Equal(lead.Id, r.LeadId));
    }

    /// <summary>
    /// The visitor always sees the thank-you page, so a submission that is silently dropped is a lost enquiry. Every one of the racing
    /// submissions must leave its trace on the single lead.
    /// </summary>
    [SqlFact]
    public async Task No_racing_submission_is_lost_each_one_is_a_source_history_row_and_a_timeline_row()
    {
        await PrepareAsync();
        const int n = 8;
        var local = Phone();
        var results = await RaceAsync(PhoneNotations(local, n).Select((p, i) => LT1Fixture.Sub(p, message: "visitor message " + i)).ToList());

        Assert.All(results, r => Assert.True(r.Success, "a racing submission was rejected: " + r.ErrorKey));
        var lead = Assert.Single(await LeadsByKeysAsync(local));

        await using var ctx = _fx.NewContext();
        Assert.Equal(n, await ctx.LeadSourceHistories.CountAsync(h => h.LeadId == lead.Id));
        Assert.Equal(1, await ctx.LeadActivities.CountAsync(a => a.LeadId == lead.Id && a.Type == LeadActivityType.Created));
        Assert.Equal(n - 1, await ctx.LeadActivities.CountAsync(a => a.LeadId == lead.Id && a.Type == LeadActivityType.DuplicateMerged));
        Assert.Equal(n - 1, lead.DuplicateCount);
        var messages = await ctx.LeadSourceHistories.Where(h => h.LeadId == lead.Id).Select(h => h.Message).ToListAsync();
        for (var i = 0; i < n; i++) Assert.Contains("visitor message " + i, messages);
    }

    [SqlFact]
    public async Task Mixed_phone_and_email_races_never_fail_and_never_break_the_one_open_lead_per_key_rule()
    {
        await PrepareAsync();
        var phone = Phone();
        var e1 = Email();
        var e2 = Email();
        var subs = new List<LeadSubmission>
        {
            LT1Fixture.Sub(phone, e1), LT1Fixture.Sub(phone, e2), LT1Fixture.Sub(email: e1), LT1Fixture.Sub(email: e2),
            LT1Fixture.Sub("+88" + phone), LT1Fixture.Sub(phone, e1), LT1Fixture.Sub(email: e2.ToUpperInvariant()), LT1Fixture.Sub("88" + phone, e2)
        };
        var results = await RaceAsync(subs);
        Assert.All(results, r => Assert.True(r.Success, "rejected: " + r.ErrorKey));

        var leads = await LeadsByKeysAsync(phone, e1);
        leads = leads.Concat(await LeadsByKeysAsync(null, e2)).DistinctBy(l => l.Id).ToList();
        var open = leads.Where(l => !l.IsClosed && l.MergedIntoLeadId == null).ToList();
        Assert.Equal(1, open.Count(l => l.NormalizedPhone == LeadNormalizer.NormalizePhone(phone)));
        Assert.Equal(1, open.Count(l => l.NormalizedEmail == e1));
        Assert.Equal(1, open.Count(l => l.NormalizedEmail == e2));
    }

    [SqlFact]
    public async Task A_race_on_a_lost_lead_inside_the_window_reopens_it_once_and_creates_no_second_lead()
    {
        await PrepareAsync();
        var local = Phone();
        var seedResult = await RaceAsync(new[] { LT1Fixture.Sub(local) });
        var leadId = seedResult[0].LeadId!.Value;
        await CloseAsync(leadId, LeadStageCodes.Lost, DateTime.UtcNow.AddDays(-5));

        var results = await RaceAsync(PhoneNotations(local, 6).Select(p => LT1Fixture.Sub(p)).ToList());
        Assert.All(results, r => Assert.True(r.Success, "rejected: " + r.ErrorKey));

        var lead = Assert.Single(await LeadsByKeysAsync(local));
        Assert.False(lead.IsClosed);
        Assert.Equal(1, results.Count(r => r.Outcome == LeadSubmitOutcome.MergedAndReopened));
        Assert.DoesNotContain(results, r => r.Outcome is LeadSubmitOutcome.Created or LeadSubmitOutcome.CreatedLinkedToPrevious);
    }

    [SqlFact]
    public async Task A_race_on_a_lead_closed_outside_the_window_starts_exactly_one_new_linked_lead()
    {
        await PrepareAsync();
        var local = Phone();
        var seedResult = await RaceAsync(new[] { LT1Fixture.Sub(local) });
        var oldId = seedResult[0].LeadId!.Value;
        await CloseAsync(oldId, LeadStageCodes.Won, DateTime.UtcNow.AddDays(-400));

        var results = await RaceAsync(PhoneNotations(local, 6).Select(p => LT1Fixture.Sub(p)).ToList());
        Assert.All(results, r => Assert.True(r.Success, "rejected: " + r.ErrorKey));

        var leads = await LeadsByKeysAsync(local);
        Assert.Equal(2, leads.Count);
        var fresh = leads.Single(l => !l.IsClosed);
        Assert.Equal(oldId, fresh.PreviousLeadId);
        Assert.True(leads.Single(l => l.Id == oldId).IsClosed);
        Assert.Equal(1, results.Count(r => r.Outcome == LeadSubmitOutcome.CreatedLinkedToPrevious));
    }

    private async Task CloseAsync(int leadId, string stageCode, DateTime closedAt)
    {
        await using var ctx = _fx.NewContext();
        var stage = await ctx.LeadStages.SingleAsync(s => s.Code == stageCode);
        var lead = await ctx.Leads.SingleAsync(l => l.Id == leadId);
        lead.StageId = stage.Id;
        lead.IsClosed = true;
        lead.ClosedAt = closedAt;
        await ctx.SaveChangesAsync();
    }

    // ------------------------------------------------------------------ the indexes underneath

    private async Task<(int StageId, int SourceId)> LookupIdsAsync()
    {
        await _fx.SeedAsync();
        await using var ctx = _fx.NewContext();
        var stage = await ctx.LeadStages.FirstAsync(s => s.Code == LeadStageCodes.New);
        var source = await ctx.LeadSources.FirstAsync(s => s.Code == LeadSourceCodes.Manual);
        return (stage.Id, source.Id);
    }

    private static Lead Raw((int StageId, int SourceId) ids, string? phone = null, string? email = null, bool closed = false, bool deleted = false,
        int? mergedInto = null, int? legacyConsult = null, string? reference = null) =>
        new()
        {
            ReferenceNo = reference ?? "LT1-" + Guid.NewGuid().ToString("N")[..20],
            Name = "raw",
            NormalizedPhone = phone,
            NormalizedEmail = email,
            StageId = ids.StageId,
            SourceId = ids.SourceId,
            IsClosed = closed,
            ClosedAt = closed ? DateTime.UtcNow : null,
            IsDeleted = deleted,
            MergedIntoLeadId = mergedInto,
            LegacyConsultId = legacyConsult
        };

    private async Task<int> InsertAsync(Lead lead)
    {
        await using var ctx = _fx.NewContext();
        ctx.Leads.Add(lead);
        await ctx.SaveChangesAsync();
        return lead.Id;
    }

    [SqlFact]
    public async Task The_database_refuses_a_second_open_lead_with_the_same_phone_or_the_same_email()
    {
        var ids = await LookupIdsAsync();
        var p = LeadNormalizer.NormalizePhone(Phone());
        var e = LeadNormalizer.NormalizeEmail(Email());

        await InsertAsync(Raw(ids, phone: p, email: e));
        await Assert.ThrowsAsync<DbUpdateException>(() => InsertAsync(Raw(ids, phone: p)));
        await Assert.ThrowsAsync<DbUpdateException>(() => InsertAsync(Raw(ids, email: e)));
        // a different person next to it is fine
        await InsertAsync(Raw(ids, phone: LeadNormalizer.NormalizePhone(Phone()), email: LeadNormalizer.NormalizeEmail(Email())));
    }

    [SqlFact]
    public async Task Closed_deleted_and_merged_away_leads_do_not_block_a_new_open_lead_with_the_same_keys()
    {
        var ids = await LookupIdsAsync();
        var p = LeadNormalizer.NormalizePhone(Phone());
        var e = LeadNormalizer.NormalizeEmail(Email());

        await InsertAsync(Raw(ids, phone: p, email: e, closed: true));
        await InsertAsync(Raw(ids, phone: p, email: e, closed: true));          // several closed ones are history, not duplicates
        await InsertAsync(Raw(ids, phone: p, email: e, deleted: true));
        var primary = await InsertAsync(Raw(ids));
        await InsertAsync(Raw(ids, phone: p, email: e, mergedInto: primary));
        await InsertAsync(Raw(ids, phone: p, email: e));                         // the one live open lead
        await Assert.ThrowsAsync<DbUpdateException>(() => InsertAsync(Raw(ids, phone: p)));
    }

    [SqlFact]
    public async Task Leads_without_contact_keys_never_collide_and_reference_numbers_and_legacy_ids_stay_unique()
    {
        var ids = await LookupIdsAsync();
        for (var i = 0; i < 3; i++) await InsertAsync(Raw(ids));

        var reference = "LT1-" + Guid.NewGuid().ToString("N")[..20];
        await InsertAsync(Raw(ids, reference: reference));
        await Assert.ThrowsAsync<DbUpdateException>(() => InsertAsync(Raw(ids, reference: reference)));

        var legacy = Random.Shared.Next(1_000_000, 2_000_000_000);
        await InsertAsync(Raw(ids, legacyConsult: legacy));
        await Assert.ThrowsAsync<DbUpdateException>(() => InsertAsync(Raw(ids, legacyConsult: legacy)));
        await InsertAsync(Raw(ids));
        await InsertAsync(Raw(ids));
    }

    // ------------------------------------------------------------------ import and legacy migration under concurrency

    [SqlFact]
    public async Task Two_imports_of_the_same_file_at_the_same_time_create_each_person_once()
    {
        await PrepareAsync();
        var phones = Enumerable.Range(0, 20).Select(_ => Phone()).ToList();
        var csv = "name,phone\r\n" + string.Join("\r\n", phones.Select((p, i) => $"Person {i},{p}")) + "\r\n";
        string actorId;
        await using (var actorCtx = _fx.NewContext()) actorId = await actorCtx.Users.Select(u => u.Id).FirstAsync(); // a real user: Lead.CreatedByUserId is a foreign key
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var tasks = Enumerable.Range(0, 2).Select(_ => Task.Run(async () =>
        {
            await gate.Task;
            using var scope = _fx.Services.CreateScope();
            var svc = scope.ServiceProvider.GetRequiredService<ILeadImportExportService>();
            LeadImportPreview preview;
            using (var s = new MemoryStream(new UTF8Encoding(false).GetBytes(csv))) preview = await svc.PreviewAsync(s);
            using var s2 = new MemoryStream(new UTF8Encoding(false).GetBytes(csv));
            return await svc.ImportAsync(s2, new LeadImportColumnMap(preview.SuggestedMap), LeadSourceCodes.CsvImport, actorId);
        })).ToArray();
        await Task.Delay(300);
        gate.SetResult();
        var results = await Task.WhenAll(tasks);

        foreach (var p in phones) Assert.Single(await LeadsByKeysAsync(p));
        Assert.Equal(20, results.Sum(r => r.Created));
        Assert.Equal(40, results.Sum(r => r.Created + r.MergedAsDuplicate + r.Rejected));
        Assert.Equal(0, results.Sum(r => r.Rejected));
    }

    [SqlFact]
    public async Task Legacy_migration_run_twice_in_parallel_still_gives_one_lead_per_person_and_the_next_runs_change_nothing()
    {
        await PrepareAsync();
        var emails = Enumerable.Range(0, 12).Select(_ => Email()).ToList();
        var contactEmails = Enumerable.Range(0, 4).Select(_ => Email()).ToList();
        var old = DateTime.UtcNow.AddDays(-200);

        await using (var ctx = _fx.NewContext())
        {
            foreach (var e in emails) ctx.Consults.Add(new Consult { Name = "Old " + e[..8], Email = e, Content = "consult", CreatedAt = old });
            // the same people wrote again with other letter case: they must NOT become second leads
            foreach (var e in emails.Take(4)) ctx.Consults.Add(new Consult { Name = "Again", Email = e.ToUpperInvariant(), Content = "again", CreatedAt = old.AddDays(1) });
            foreach (var e in contactEmails)
            {
                ctx.Contacts.Add(new Contact
                {
                    Name = "Contact", Email = e, Message = "hello", CreatedAt = old,
                    Replies = { new ContactReply { IsIncoming = true, Subject = "Re", Message = "reply", FromName = "C", FromEmail = e, ToEmail = "admin@x.test", EmailMessageId = "<" + Guid.NewGuid().ToString("N") + "@x.test>", MessageDate = old.AddHours(1) } }
                });
            }
            await ctx.SaveChangesAsync();
        }

        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runs = Enumerable.Range(0, 2).Select(_ => Task.Run(async () =>
        {
            await gate.Task;
            using var scope = _fx.Services.CreateScope();
            return await scope.ServiceProvider.GetRequiredService<ILeadLegacyMigrator>().MigrateAsync();
        })).ToArray();
        await Task.Delay(300);
        gate.SetResult();
        await Task.WhenAll(runs);                       // neither run may throw

        // a sequential run finishes whatever the parallel runs left over (the migration is meant to run on every start)
        using (var scope = _fx.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<ILeadLegacyMigrator>().MigrateAsync();

        var all = emails.Concat(contactEmails).ToList();
        await using (var ctx = _fx.NewContext())
        {
            var leads = await ctx.Leads.IgnoreQueryFilters().Where(l => l.NormalizedEmail != null && all.Contains(l.NormalizedEmail)).ToListAsync();
            Assert.Equal(all.Count, leads.Count);
            Assert.Equal(all.Count, leads.Select(l => l.NormalizedEmail).Distinct().Count());
            foreach (var l in leads)
                Assert.Equal(1, await ctx.LeadActivities.CountAsync(a => a.LeadId == l.Id && a.Type == LeadActivityType.Created));
        }

        // and now it is a no-op
        int Total(ApplicationDbContext c) => c.Leads.IgnoreQueryFilters().Count() + c.LeadActivities.Count() + c.LeadSourceHistories.Count();
        int before;
        await using (var ctx = _fx.NewContext()) before = Total(ctx);
        LeadLegacyMigrationResult again;
        using (var scope = _fx.Services.CreateScope())
            again = await scope.ServiceProvider.GetRequiredService<ILeadLegacyMigrator>().MigrateAsync();
        Assert.Equal(0, again.ConsultsImported);
        Assert.Equal(0, again.ContactsImported);
        Assert.Equal(0, again.MergedIntoExisting);
        await using (var ctx = _fx.NewContext()) Assert.Equal(before, Total(ctx));
    }
}
