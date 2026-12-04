using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Application.Services.Leads;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Infrastructure.Data;
using BakkahHolding.Tests.Infrastructure;

namespace BakkahHolding.Tests;

/// <summary>
/// LT1 shared fixture: one seeded in-memory application per test class. Every test uses its own phone / email values, so tests do not
/// see each other's leads. Settings that a test changes are restored by that test.
/// </summary>
public sealed class LT1Fixture : IAsyncLifetime
{
    private static int _seq = 100_000;

    public BakkahWebFactory Factory { get; } = new();

    public async Task InitializeAsync() => await Factory.SeedAsync();

    public Task DisposeAsync()
    {
        Factory.Dispose();
        return Task.CompletedTask;
    }

    /// <summary>A unique Bangladesh mobile in local format: 01712 + 6 digits (11 digits).</summary>
    public static string NewLocalPhone() => "01712" + Interlocked.Increment(ref _seq).ToString("D6");

    public static string NewEmail() => "lt1." + Guid.NewGuid().ToString("N") + "@example.com";

    public static LeadSubmission Sub(
        string? phone = null, string? email = null, string source = LeadSourceCodes.WebsiteContact, string? form = "contact",
        string? name = "Rahim", string? message = null, LeadInterestType interest = LeadInterestType.General,
        bool consent = false, bool marketing = false, string? owner = null, string? consentText = null, string? consentVersion = null,
        DateTime? at = null, bool notify = false, int? propertyId = null) =>
        new()
        {
            Name = name,
            Phone = phone,
            Email = email,
            Message = message,
            SourceCode = source,
            FormKey = form,
            InterestType = interest,
            ConsentGiven = consent,
            MarketingConsent = marketing,
            ConsentText = consentText,
            ConsentTextVersion = consentVersion,
            OwnerUserId = owner,
            SubmittedAtUtc = at,
            SuppressNotifications = !notify,
            PropertyId = propertyId
        };

    public async Task<T> RunAsync<T>(Func<IServiceProvider, Task<T>> action)
    {
        using var scope = Factory.Services.CreateScope();
        return await action(scope.ServiceProvider);
    }

    public async Task RunVoidAsync(Func<IServiceProvider, Task> action)
    {
        using var scope = Factory.Services.CreateScope();
        await action(scope.ServiceProvider);
    }

    public Task<LeadSubmitResult> SubmitAsync(LeadSubmission s) =>
        RunAsync(sp => sp.GetRequiredService<ILeadService>().CreateOrMergeAsync(s));

    /// <summary>Every lead (also closed / deleted / merged) that carries the normalized phone OR email, oldest first.</summary>
    public Task<List<Lead>> LeadsByKeysAsync(string? phone, string? email = null) => RunAsync(async sp =>
    {
        var db = sp.GetRequiredService<ApplicationDbContext>();
        var p = LeadNormalizer.NormalizePhone(phone);
        var e = LeadNormalizer.NormalizeEmail(email);
        return await db.Leads.IgnoreQueryFilters().AsNoTracking()
            .Where(l => (p != null && l.NormalizedPhone == p) || (e != null && l.NormalizedEmail == e))
            .OrderBy(l => l.Id).ToListAsync();
    });

    public Task<Lead> GetLeadAsync(int id) => RunAsync(async sp =>
        await sp.GetRequiredService<ApplicationDbContext>().Leads.IgnoreQueryFilters().AsNoTracking().SingleAsync(l => l.Id == id));

    public Task<List<LeadActivity>> ActivitiesAsync(int leadId) => RunAsync(async sp =>
        await sp.GetRequiredService<ApplicationDbContext>().LeadActivities.AsNoTracking().Where(a => a.LeadId == leadId).OrderBy(a => a.Id).ToListAsync());

    public Task<List<LeadSourceHistory>> HistoryAsync(int leadId) => RunAsync(async sp =>
        await sp.GetRequiredService<ApplicationDbContext>().LeadSourceHistories.AsNoTracking().Where(h => h.LeadId == leadId).OrderBy(h => h.Id).ToListAsync());

    public Task<List<LeadConsent>> ConsentsAsync(int leadId) => RunAsync(async sp =>
        await sp.GetRequiredService<ApplicationDbContext>().LeadConsents.AsNoTracking().Where(c => c.LeadId == leadId).OrderBy(c => c.Id).ToListAsync());

    public Task<int> SourceIdAsync(string code) => RunAsync(async sp =>
        await sp.GetRequiredService<ApplicationDbContext>().LeadSources.Where(s => s.Code == code).Select(s => s.Id).SingleAsync());

    public Task<string> StageCodeAsync(int stageId) => RunAsync(async sp =>
        await sp.GetRequiredService<ApplicationDbContext>().LeadStages.Where(s => s.Id == stageId).Select(s => s.Code).SingleAsync());

    /// <summary>Closes a lead as if an agent had moved it to the Won / Lost stage <paramref name="closedAtUtc"/>.</summary>
    public Task CloseAsync(int leadId, string stageCode, DateTime closedAtUtc) => RunVoidAsync(async sp =>
    {
        var db = sp.GetRequiredService<ApplicationDbContext>();
        var stage = await db.LeadStages.SingleAsync(s => s.Code == stageCode);
        var lead = await db.Leads.SingleAsync(l => l.Id == leadId);
        lead.StageId = stage.Id;
        lead.IsClosed = true;
        lead.ClosedAt = closedAtUtc;
        await db.SaveChangesAsync();
    });

    public async Task<LeadSettingsModel> GetSettingsCopyAsync()
    {
        var current = await RunAsync(sp => sp.GetRequiredService<ILeadSettingsService>().GetAsync());
        return JsonSerializer.Deserialize<LeadSettingsModel>(JsonSerializer.Serialize(current))!;
    }

    public async Task ChangeSettingsAsync(Action<LeadSettingsModel> change)
    {
        var copy = await GetSettingsCopyAsync();
        change(copy);
        await SaveSettingsAsync(copy);
    }

    public Task SaveSettingsAsync(LeadSettingsModel model) =>
        RunVoidAsync(sp => sp.GetRequiredService<ILeadSettingsService>().SaveAsync(model, "lt1"));
}

/// <summary>
/// LT1: automatic duplicate handling on capture. A new submission that matches an open lead by normalized phone OR email is merged into
/// it (never a second lead); closed leads follow the reopen window; every merge leaves a timeline row and a source history row.
/// </summary>
public class LT1LeadDedupeTests : IClassFixture<LT1Fixture>
{
    private readonly LT1Fixture _fx;

    public LT1LeadDedupeTests(LT1Fixture fx) => _fx = fx;

    // ------------------------------------------------------------------ same person, any format

    [Fact]
    public async Task The_same_phone_typed_in_every_bangladesh_format_merges_into_one_lead()
    {
        var local = LT1Fixture.NewLocalPhone();
        var formats = new[]
        {
            "+88" + local, "88" + local, "0088" + local, local.Insert(5, "-"),
            "+880 " + local.Substring(1, 4) + " " + local.Substring(5), local.Substring(1)
        };

        var first = await _fx.SubmitAsync(LT1Fixture.Sub(local, message: "first"));
        Assert.Equal(LeadSubmitOutcome.Created, first.Outcome);
        Assert.False(first.WasDuplicate);

        foreach (var f in formats)
        {
            var r = await _fx.SubmitAsync(LT1Fixture.Sub(f, message: "again " + f));
            Assert.Equal(LeadSubmitOutcome.MergedIntoOpen, r.Outcome);
            Assert.True(r.WasDuplicate);
            Assert.Equal(first.LeadId, r.LeadId);
            Assert.Equal(first.ReferenceNo, r.ReferenceNo);
        }

        var lead = Assert.Single(await _fx.LeadsByKeysAsync(local));
        Assert.Equal(formats.Length, lead.DuplicateCount);
        Assert.Equal("880" + local.Substring(1), lead.NormalizedPhone);
    }

    [Fact]
    public async Task The_same_email_in_any_case_with_spaces_merges_into_one_lead()
    {
        var email = LT1Fixture.NewEmail();
        var first = await _fx.SubmitAsync(LT1Fixture.Sub(email: email));
        var again = await _fx.SubmitAsync(LT1Fixture.Sub(email: "  " + email.ToUpperInvariant() + " "));

        Assert.Equal(LeadSubmitOutcome.Created, first.Outcome);
        Assert.Equal(LeadSubmitOutcome.MergedIntoOpen, again.Outcome);
        Assert.Equal(first.LeadId, again.LeadId);
        var lead = Assert.Single(await _fx.LeadsByKeysAsync(null, email));
        Assert.Equal(email, lead.NormalizedEmail);
    }

    [Fact]
    public async Task A_match_on_phone_OR_on_email_alone_is_enough_and_unrelated_people_stay_separate()
    {
        var phoneA = LT1Fixture.NewLocalPhone();
        var phoneB = LT1Fixture.NewLocalPhone();
        var email = LT1Fixture.NewEmail();

        var first = await _fx.SubmitAsync(LT1Fixture.Sub(phoneA, email));

        // new phone, same email: merged, the extra phone is kept as the alternate number
        var byEmail = await _fx.SubmitAsync(LT1Fixture.Sub(phoneB, email));
        Assert.Equal(LeadSubmitOutcome.MergedIntoOpen, byEmail.Outcome);
        Assert.Equal(first.LeadId, byEmail.LeadId);
        var lead = await _fx.GetLeadAsync(first.LeadId!.Value);
        Assert.Equal("+880" + phoneB.Substring(1), lead.AlternatePhone);
        Assert.Equal("880" + phoneA.Substring(1), lead.NormalizedPhone);

        // same phone, no email at all
        var byPhone = await _fx.SubmitAsync(LT1Fixture.Sub("+88" + phoneA));
        Assert.Equal(first.LeadId, byPhone.LeadId);
        Assert.True(byPhone.WasDuplicate);

        // a different person
        var other = await _fx.SubmitAsync(LT1Fixture.Sub(LT1Fixture.NewLocalPhone(), LT1Fixture.NewEmail()));
        Assert.Equal(LeadSubmitOutcome.Created, other.Outcome);
        Assert.NotEqual(first.LeadId, other.LeadId);
    }

    [Fact]
    public async Task A_merge_writes_the_timeline_row_and_the_source_history_and_keeps_the_original_details()
    {
        var phone = LT1Fixture.NewLocalPhone();
        var email1 = LT1Fixture.NewEmail();
        var email2 = LT1Fixture.NewEmail();

        var first = await _fx.SubmitAsync(LT1Fixture.Sub(phone, email1, name: "Rahim", message: "I want a flat", form: "contact"));
        var second = await _fx.SubmitAsync(LT1Fixture.Sub("+88" + phone, email2, source: LeadSourceCodes.WebsiteProperty, form: "property-inquiry",
            name: "R. Rahman", message: "Need a 3 bed in Gulshan", interest: LeadInterestType.BuyProperty));
        Assert.Equal(LeadSubmitOutcome.MergedIntoOpen, second.Outcome);

        var id = first.LeadId!.Value;
        var lead = await _fx.GetLeadAsync(id);
        Assert.Equal("Rahim", lead.Name);                     // newer details never overwrite
        Assert.Equal("I want a flat", lead.Message);
        Assert.Equal(email1, lead.NormalizedEmail);
        Assert.Equal(1, lead.DuplicateCount);
        Assert.Matches(@"^LD-\d{4}-\d{6}$", lead.ReferenceNo);

        var activities = await _fx.ActivitiesAsync(id);
        Assert.Single(activities, a => a.Type == LeadActivityType.Created);
        var merged = Assert.Single(activities, a => a.Type == LeadActivityType.DuplicateMerged);
        Assert.Equal("Need a 3 bed in Gulshan", merged.Body);
        Assert.True(merged.IsSystem);
        Assert.NotNull(merged.DataJson);
        using (var doc = JsonDocument.Parse(merged.DataJson!))
        {
            Assert.Equal(email2, doc.RootElement.GetProperty("email").GetString());
            Assert.Equal("Need a 3 bed in Gulshan", doc.RootElement.GetProperty("message").GetString());
            Assert.Equal(LeadSourceCodes.WebsiteProperty, doc.RootElement.GetProperty("source").GetString());
        }

        var history = await _fx.HistoryAsync(id);
        Assert.Equal(2, history.Count);
        Assert.True(history[0].IsInitial);
        Assert.Equal(await _fx.SourceIdAsync(LeadSourceCodes.WebsiteContact), history[0].SourceId);
        Assert.False(history[1].IsInitial);
        Assert.Equal(await _fx.SourceIdAsync(LeadSourceCodes.WebsiteProperty), history[1].SourceId);
        Assert.Equal("property-inquiry", history[1].FormKey);
        Assert.Contains(email2, history[1].SubmittedJson!);
        Assert.Equal("Need a 3 bed in Gulshan", history[1].Message);

        // the first source of the lead is not rewritten by the later one
        Assert.Equal(await _fx.SourceIdAsync(LeadSourceCodes.WebsiteContact), lead.SourceId);
    }

    [Fact]
    public async Task A_merge_updates_the_interest_but_a_newsletter_signup_never_replaces_a_specific_interest()
    {
        var phone = LT1Fixture.NewLocalPhone();
        var first = await _fx.SubmitAsync(LT1Fixture.Sub(phone, interest: LeadInterestType.General));
        Assert.Equal(LeadInterestType.General, (await _fx.GetLeadAsync(first.LeadId!.Value)).InterestType);

        await _fx.SubmitAsync(LT1Fixture.Sub(phone, source: LeadSourceCodes.WebsiteProject, form: "project-inquiry", interest: LeadInterestType.Project));
        Assert.Equal(LeadInterestType.Project, (await _fx.GetLeadAsync(first.LeadId.Value)).InterestType);

        await _fx.SubmitAsync(LT1Fixture.Sub(phone, source: LeadSourceCodes.Newsletter, form: "newsletter", interest: LeadInterestType.Newsletter));
        Assert.Equal(LeadInterestType.Project, (await _fx.GetLeadAsync(first.LeadId.Value)).InterestType);
    }

    [Fact]
    public async Task A_merge_bumps_the_score_by_the_configured_amount_but_never_a_manual_score()
    {
        var original = await _fx.GetSettingsCopyAsync();
        try
        {
            await _fx.ChangeSettingsAsync(s => s.DuplicateScoreBump = 7);

            var phone = LT1Fixture.NewLocalPhone();
            var first = await _fx.SubmitAsync(LT1Fixture.Sub(phone));
            var before = (await _fx.GetLeadAsync(first.LeadId!.Value)).Score;
            await _fx.SubmitAsync(LT1Fixture.Sub(phone, message: "again"));
            var after = (await _fx.GetLeadAsync(first.LeadId.Value)).Score;
            Assert.True(after >= before + 7, $"score {before} -> {after}");

            // manual override: the score is the agent's decision
            var manualPhone = LT1Fixture.NewLocalPhone();
            var manual = await _fx.SubmitAsync(LT1Fixture.Sub(manualPhone));
            await _fx.RunVoidAsync(async sp =>
            {
                var db = sp.GetRequiredService<ApplicationDbContext>();
                var l = await db.Leads.SingleAsync(x => x.Id == manual.LeadId);
                l.Score = 50;
                l.ScoreIsManual = true;
                await db.SaveChangesAsync();
            });
            await _fx.SubmitAsync(LT1Fixture.Sub(manualPhone, message: "again"));
            Assert.Equal(50, (await _fx.GetLeadAsync(manual.LeadId!.Value)).Score);
        }
        finally
        {
            await _fx.SaveSettingsAsync(original);
        }
    }

    [Fact]
    public async Task A_merge_notifies_the_owner_of_the_lead()
    {
        var ownerId = await _fx.RunAsync(sp => sp.GetRequiredService<ApplicationDbContext>().Users.Where(u => u.IsActive).Select(u => u.Id).FirstAsync());
        var phone = LT1Fixture.NewLocalPhone();
        var first = await _fx.SubmitAsync(LT1Fixture.Sub(phone, owner: ownerId, notify: true));
        var url = "/Admin/Leads/Details/" + first.LeadId;

        Task<int> CountAsync() => _fx.RunAsync(sp =>
            sp.GetRequiredService<ApplicationDbContext>().UserNotifications.CountAsync(n => n.UserId == ownerId && n.ActionUrl == url));

        var before = await CountAsync();
        var again = await _fx.SubmitAsync(LT1Fixture.Sub("+88" + phone, notify: true));
        Assert.True(again.WasDuplicate);
        Assert.Equal(before + 1, await CountAsync());
    }

    // ------------------------------------------------------------------ no usable contact

    [Theory]
    [InlineData(null, null)]
    [InlineData("", "  ")]
    [InlineData("abc", null)]
    [InlineData(null, "not-an-email")]
    [InlineData("12", "a@b")]
    public async Task A_submission_without_a_usable_phone_or_email_is_rejected_and_stores_nothing(string? phone, string? email)
    {
        var before = await _fx.RunAsync(sp => sp.GetRequiredService<ApplicationDbContext>().Leads.IgnoreQueryFilters().CountAsync());
        var r = await _fx.SubmitAsync(LT1Fixture.Sub(phone, email, name: "Nobody"));
        Assert.Equal(LeadSubmitOutcome.Rejected, r.Outcome);
        Assert.False(r.Success);
        Assert.Null(r.LeadId);
        Assert.Equal("leads.err.noContact", r.ErrorKey);
        Assert.Equal(before, await _fx.RunAsync(sp => sp.GetRequiredService<ApplicationDbContext>().Leads.IgnoreQueryFilters().CountAsync()));
    }

    // ------------------------------------------------------------------ two leads match two different keys

    [Fact]
    public async Task One_submission_matching_two_open_leads_merges_into_the_oldest_and_flags_a_possible_duplicate()
    {
        var phone = LT1Fixture.NewLocalPhone();
        var email = LT1Fixture.NewEmail();
        var a = await _fx.SubmitAsync(LT1Fixture.Sub(phone));
        var b = await _fx.SubmitAsync(LT1Fixture.Sub(email: email));
        Assert.NotEqual(a.LeadId, b.LeadId);

        var both = await _fx.SubmitAsync(LT1Fixture.Sub(phone, email));
        Assert.Equal(LeadSubmitOutcome.MergedIntoOpen, both.Outcome);
        Assert.Equal(a.LeadId, both.LeadId);                                   // oldest wins, no third lead
        Assert.Equal(2, (await _fx.LeadsByKeysAsync(phone, email)).Count);

        var note = (await _fx.ActivitiesAsync(a.LeadId!.Value)).Single(x => x.Type == LeadActivityType.Note);
        using var doc = JsonDocument.Parse(note.DataJson!);
        Assert.Equal(b.LeadId, doc.RootElement.GetProperty("suggestMergeLeadId").GetInt32());
    }

    // ------------------------------------------------------------------ closed leads and the reopen window

    [Theory]
    [InlineData(1, true)]
    [InlineData(89, true)]
    [InlineData(91, false)]
    [InlineData(400, false)]
    public async Task A_returning_customer_with_a_won_lead_always_gets_a_new_linked_open_lead(int closedDaysAgo, bool inside)
    {
        Assert.Equal(90, (await _fx.GetSettingsCopyAsync()).ReopenWindowDays);
        var phone = LT1Fixture.NewLocalPhone();
        var first = await _fx.SubmitAsync(LT1Fixture.Sub(phone));
        await _fx.CloseAsync(first.LeadId!.Value, LeadStageCodes.Won, DateTime.UtcNow.AddDays(-closedDaysAgo));

        var again = await _fx.SubmitAsync(LT1Fixture.Sub("+88" + phone, message: "back again"));
        var leads = await _fx.LeadsByKeysAsync(phone);

        // Won leads stay history inside AND outside the window: the new interest becomes a new open lead linked to the old one.
        {
            Assert.Equal(LeadSubmitOutcome.CreatedLinkedToPrevious, again.Outcome);
            Assert.NotEqual(first.LeadId, again.LeadId);
            Assert.Equal(2, leads.Count);
            var fresh = leads.Single(l => l.Id == again.LeadId);
            Assert.False(fresh.IsClosed);
            Assert.Equal(first.LeadId, fresh.PreviousLeadId);
            Assert.True(leads.Single(l => l.Id == first.LeadId).IsClosed);   // history untouched

            // the next submission joins the NEW open lead, not the old closed one
            var third = await _fx.SubmitAsync(LT1Fixture.Sub(phone));
            Assert.Equal(again.LeadId, third.LeadId);
            Assert.Equal(LeadSubmitOutcome.MergedIntoOpen, third.Outcome);
        }
    }

    [Fact]
    public async Task A_closed_lost_lead_inside_the_window_is_reopened_into_the_default_open_stage()
    {
        var phone = LT1Fixture.NewLocalPhone();
        var first = await _fx.SubmitAsync(LT1Fixture.Sub(phone));
        await _fx.CloseAsync(first.LeadId!.Value, LeadStageCodes.Lost, DateTime.UtcNow.AddDays(-5));

        var again = await _fx.SubmitAsync(LT1Fixture.Sub(phone, message: "changed my mind"));
        Assert.Equal(LeadSubmitOutcome.MergedAndReopened, again.Outcome);
        Assert.True(again.WasDuplicate);
        Assert.Equal(first.LeadId, again.LeadId);

        var lead = await _fx.GetLeadAsync(first.LeadId.Value);
        Assert.False(lead.IsClosed);
        Assert.Null(lead.ClosedAt);
        Assert.Null(lead.LostReasonId);
        Assert.Equal(LeadStageCodes.New, await _fx.StageCodeAsync(lead.StageId));
        Assert.Contains(await _fx.ActivitiesAsync(lead.Id), a => a.Type == LeadActivityType.Reopened);
        Assert.Single(await _fx.LeadsByKeysAsync(phone));
    }

    [Fact]
    public async Task A_reopen_window_of_zero_days_always_starts_a_new_linked_lead_for_a_closed_one()
    {
        var original = await _fx.GetSettingsCopyAsync();
        try
        {
            await _fx.ChangeSettingsAsync(s => s.ReopenWindowDays = 0);
            var phone = LT1Fixture.NewLocalPhone();
            var first = await _fx.SubmitAsync(LT1Fixture.Sub(phone));
            await _fx.CloseAsync(first.LeadId!.Value, LeadStageCodes.Lost, DateTime.UtcNow.AddMinutes(-1));

            var again = await _fx.SubmitAsync(LT1Fixture.Sub(phone));
            Assert.Equal(LeadSubmitOutcome.CreatedLinkedToPrevious, again.Outcome);
            Assert.Equal(first.LeadId, (await _fx.GetLeadAsync(again.LeadId!.Value)).PreviousLeadId);
        }
        finally
        {
            await _fx.SaveSettingsAsync(original);
        }
    }

    [Fact]
    public async Task An_open_lead_wins_over_a_closed_lead_that_shares_the_other_contact_detail()
    {
        var phone = LT1Fixture.NewLocalPhone();
        var email = LT1Fixture.NewEmail();
        var closed = await _fx.SubmitAsync(LT1Fixture.Sub(phone));
        await _fx.CloseAsync(closed.LeadId!.Value, LeadStageCodes.Lost, DateTime.UtcNow.AddDays(-3));
        var open = await _fx.SubmitAsync(LT1Fixture.Sub(email: email));
        Assert.NotEqual(closed.LeadId, open.LeadId);

        var r = await _fx.SubmitAsync(LT1Fixture.Sub(phone, email));
        Assert.Equal(LeadSubmitOutcome.MergedIntoOpen, r.Outcome);
        Assert.Equal(open.LeadId, r.LeadId);
        Assert.True((await _fx.GetLeadAsync(closed.LeadId.Value)).IsClosed);   // not reopened behind the open lead's back
    }

    // ------------------------------------------------------------------ leads that no longer count

    [Fact]
    public async Task An_anonymized_lead_frees_its_contact_keys_so_the_person_can_come_back_as_a_new_lead()
    {
        var phone = LT1Fixture.NewLocalPhone();
        var first = await _fx.SubmitAsync(LT1Fixture.Sub(phone));
        var anon = await _fx.RunAsync(sp => sp.GetRequiredService<ILeadService>().AnonymizeAsync(first.LeadId!.Value, LeadScope.All("lt1"), "lt1"));
        Assert.True(anon.Success);

        var again = await _fx.SubmitAsync(LT1Fixture.Sub(phone));
        Assert.Equal(LeadSubmitOutcome.Created, again.Outcome);
        Assert.NotEqual(first.LeadId, again.LeadId);
        var old = await _fx.GetLeadAsync(first.LeadId.Value);
        Assert.NotNull(old.AnonymizedAt);
        Assert.Null(old.NormalizedPhone);
    }

    [Fact]
    public async Task A_soft_deleted_lead_is_not_a_duplicate()
    {
        var phone = LT1Fixture.NewLocalPhone();
        var first = await _fx.SubmitAsync(LT1Fixture.Sub(phone));
        var deleted = await _fx.RunAsync(sp => sp.GetRequiredService<ILeadService>().DeleteAsync(first.LeadId!.Value, LeadScope.All("lt1"), "lt1"));
        Assert.True(deleted.Success);

        var again = await _fx.SubmitAsync(LT1Fixture.Sub(phone));
        Assert.Equal(LeadSubmitOutcome.Created, again.Outcome);
        Assert.NotEqual(first.LeadId, again.LeadId);
    }

    // ------------------------------------------------------------------ manual merge / unmerge

    [Fact]
    public async Task Manual_merge_moves_the_records_and_unmerge_restores_them()
    {
        var phoneA = LT1Fixture.NewLocalPhone();
        var phoneB = LT1Fixture.NewLocalPhone();
        var a = await _fx.SubmitAsync(LT1Fixture.Sub(phoneA, name: "Primary"));
        var b = await _fx.SubmitAsync(LT1Fixture.Sub(phoneB, name: "Secondary", message: "from b"));
        var scope = LeadScope.All("lt1");

        var merged = await _fx.RunAsync(sp => sp.GetRequiredService<ILeadDuplicateService>().MergeAsync(a.LeadId!.Value, b.LeadId!.Value, scope, "lt1"));
        Assert.True(merged.Success);
        var secondary = await _fx.GetLeadAsync(b.LeadId.Value);
        Assert.Equal(a.LeadId, secondary.MergedIntoLeadId);
        Assert.Equal(1, (await _fx.GetLeadAsync(a.LeadId.Value)).DuplicateCount);
        Assert.Equal(2, (await _fx.HistoryAsync(a.LeadId.Value)).Count);
        Assert.Empty(await _fx.HistoryAsync(b.LeadId.Value));

        // a merged-away lead is not shown as a lead any more and cannot be merged twice
        var again = await _fx.RunAsync(sp => sp.GetRequiredService<ILeadDuplicateService>().MergeAsync(a.LeadId.Value, b.LeadId.Value, scope, "lt1"));
        Assert.False(again.Success);

        var restored = await _fx.RunAsync(sp => sp.GetRequiredService<ILeadDuplicateService>().UnmergeAsync(b.LeadId.Value, scope, "lt1"));
        Assert.True(restored.Success);
        Assert.Null((await _fx.GetLeadAsync(b.LeadId.Value)).MergedIntoLeadId);
        Assert.Equal(0, (await _fx.GetLeadAsync(a.LeadId.Value)).DuplicateCount);
        Assert.Single(await _fx.HistoryAsync(a.LeadId.Value));
        Assert.Single(await _fx.HistoryAsync(b.LeadId.Value));

        // and the restored lead is an open lead again: the next submission joins it
        var next = await _fx.SubmitAsync(LT1Fixture.Sub(phoneB));
        Assert.Equal(b.LeadId, next.LeadId);
    }

    [Fact]
    public async Task Manual_merge_cannot_be_done_by_someone_who_may_not_see_the_leads()
    {
        var a = await _fx.SubmitAsync(LT1Fixture.Sub(LT1Fixture.NewLocalPhone()));
        var b = await _fx.SubmitAsync(LT1Fixture.Sub(LT1Fixture.NewLocalPhone()));

        var denied = await _fx.RunAsync(sp => sp.GetRequiredService<ILeadDuplicateService>()
            .MergeAsync(a.LeadId!.Value, b.LeadId!.Value, LeadScope.Own("stranger"), "stranger"));
        Assert.False(denied.Success);
        Assert.Null((await _fx.GetLeadAsync(b.LeadId.Value)).MergedIntoLeadId);

        var candidates = await _fx.RunAsync(sp => sp.GetRequiredService<ILeadDuplicateService>().FindCandidatesAsync(a.LeadId.Value, LeadScope.None("stranger")));
        Assert.Empty(candidates);
    }

    /// <summary>
    /// After an admin merged B into A, the person who owns B's phone is the same person as A. A new submission with B's phone must
    /// join A; it must not start a third lead.
    /// </summary>
    [Fact]
    public async Task A_submission_with_the_contact_detail_of_a_manually_merged_lead_joins_the_primary()
    {
        var phoneA = LT1Fixture.NewLocalPhone();
        var phoneB = LT1Fixture.NewLocalPhone();
        var a = await _fx.SubmitAsync(LT1Fixture.Sub(phoneA));
        var b = await _fx.SubmitAsync(LT1Fixture.Sub(phoneB));
        Assert.True((await _fx.RunAsync(sp => sp.GetRequiredService<ILeadDuplicateService>()
            .MergeAsync(a.LeadId!.Value, b.LeadId!.Value, LeadScope.All("lt1"), "lt1"))).Success);

        var later = await _fx.SubmitAsync(LT1Fixture.Sub(phoneB, message: "calling from my other number"));
        Assert.Equal(a.LeadId, later.LeadId);
        Assert.True(later.WasDuplicate);
    }

    // ------------------------------------------------------------------ consent

    [Fact]
    public async Task Consent_is_recorded_with_the_exact_text_version_and_marketing_choice()
    {
        var phone = LT1Fixture.NewLocalPhone();
        var r = await _fx.SubmitAsync(LT1Fixture.Sub(phone, consent: true, marketing: true, consentText: "I agree to be contacted (v3)", consentVersion: "3"));
        var id = r.LeadId!.Value;

        var consents = await _fx.ConsentsAsync(id);
        Assert.Equal(2, consents.Count);
        var contact = Assert.Single(consents, c => c.Purpose == LeadConsentPurpose.Contact);
        Assert.Equal("I agree to be contacted (v3)", contact.ConsentText);
        Assert.Equal("3", contact.TextVersion);
        Assert.Equal("contact", contact.FormKey);
        Assert.Null(contact.WithdrawnAt);
        Assert.Single(consents, c => c.Purpose == LeadConsentPurpose.Marketing);

        var lead = await _fx.GetLeadAsync(id);
        Assert.True(lead.ConsentGiven);
        Assert.NotNull(lead.ConsentAt);
    }

    [Fact]
    public async Task Without_consent_nothing_is_recorded_and_a_later_consenting_duplicate_adds_the_record()
    {
        var phone = LT1Fixture.NewLocalPhone();
        var r = await _fx.SubmitAsync(LT1Fixture.Sub(phone, consent: false));
        var id = r.LeadId!.Value;
        Assert.Empty(await _fx.ConsentsAsync(id));
        Assert.False((await _fx.GetLeadAsync(id)).ConsentGiven);

        var again = await _fx.SubmitAsync(LT1Fixture.Sub("+88" + phone, consent: true, consentText: "ok", consentVersion: "1"));
        Assert.Equal(id, again.LeadId);
        var consents = await _fx.ConsentsAsync(id);
        Assert.Equal(LeadConsentPurpose.Contact, Assert.Single(consents).Purpose);
        Assert.True((await _fx.GetLeadAsync(id)).ConsentGiven);
    }

    // ------------------------------------------------------------------ hostile / odd input

    [Fact]
    public async Task An_unknown_source_code_falls_back_to_manual_and_a_bad_property_id_does_not_break_the_insert()
    {
        var phone = LT1Fixture.NewLocalPhone();
        var r = await _fx.SubmitAsync(LT1Fixture.Sub(phone, source: "no-such-source", propertyId: 987_654_321));
        Assert.True(r.Success);

        var lead = await _fx.GetLeadAsync(r.LeadId!.Value);
        Assert.Equal(await _fx.SourceIdAsync(LeadSourceCodes.Manual), lead.SourceId);
        Assert.Null(lead.PropertyId);
    }

    [Fact]
    public async Task Control_characters_are_stripped_and_very_long_text_is_cut_to_the_column_size()
    {
        var phone = LT1Fixture.NewLocalPhone();
        var r = await _fx.SubmitAsync(LT1Fixture.Sub(phone, name: "Ra\u0000him\u0007 " + new string('x', 500), message: new string('m', 9000)));
        Assert.True(r.Success);

        var lead = await _fx.GetLeadAsync(r.LeadId!.Value);
        Assert.StartsWith("Rahim ", lead.Name);
        Assert.True(lead.Name.Length <= 200);
        Assert.DoesNotContain('\u0000', lead.Name);
        Assert.True(lead.Message!.Length <= 4000);
    }

    [Fact]
    public async Task A_submission_with_only_a_phone_gets_a_readable_fallback_name()
    {
        var phone = LT1Fixture.NewLocalPhone();
        var r = await _fx.SubmitAsync(LT1Fixture.Sub(phone, name: null));
        Assert.Equal("+880" + phone.Substring(1), (await _fx.GetLeadAsync(r.LeadId!.Value)).Name);
    }
}
