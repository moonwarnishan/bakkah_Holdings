using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Application.Services.Leads;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Infrastructure.Data;
using BakkahHolding.Infrastructure.Services.Leads.Insights;
using BakkahHolding.Tests.Infrastructure;

namespace BakkahHolding.Tests;

/// <summary>LM5: scoring engine, conversion through the existing services, account linking and scoped reports (EF InMemory, fake booking and pipeline).</summary>
public class LeadInsightsTests
{
    // ---------------------------------------------------------------- fakes

    private sealed class FakeBookings : IBookingService
    {
        public bool Succeed { get; set; } = true;
        public int Created { get; private set; }
        public CreateBookingRequest? LastRequest { get; private set; }

        public Task<BookingResult> CreateAsync(CreateBookingRequest request, CancellationToken ct = default)
        {
            LastRequest = request;
            if (!Succeed) return Task.FromResult(BookingResult.Fail("property not available"));
            Created++;
            return Task.FromResult(new BookingResult(true, new Booking { Id = 77, ReferenceNo = "BK-77", PropertyId = request.PropertyId, UserId = request.UserId, TotalPrice = 5000000m }, null));
        }

        public Task<PaymentSessionResult> StartPaymentAsync(int bookingId, string userId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<Booking?> GetAsync(int id, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<Booking?> GetForUserAsync(int id, string userId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<Booking>> ListForUserAsync(string userId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<PagedList<Booking>> SearchAsync(BookingSearch search, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<BookingResult> CancelAsync(int bookingId, string actorUserId, bool isAdmin, string? reason, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<BookingResult> CompleteAsync(int bookingId, string adminUserId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<int> ExpireStaleAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task RecomputePropertyStatusAsync(int propertyId, CancellationToken ct = default) => throw new NotSupportedException();
    }

    /// <summary>Moves the lead to the stage and closes it like the real pipeline service does for Won / Lost.</summary>
    private sealed class FakePipeline : ILeadPipelineService
    {
        private readonly ApplicationDbContext _db;
        public FakePipeline(ApplicationDbContext db) => _db = db;

        public async Task<LeadResult> MoveToStageAsync(int leadId, int stageId, int? lostReasonId, string? note, LeadScope scope, string actorUserId, CancellationToken ct = default)
        {
            var lead = await LeadScopeFilter.Apply(_db.Leads, scope).FirstOrDefaultAsync(l => l.Id == leadId, ct);
            if (lead == null) return LeadResult.Fail("leads.err.notFound");
            var stage = await _db.LeadStages.FirstAsync(s => s.Id == stageId, ct);
            lead.StageId = stageId;
            lead.IsClosed = stage.Type != LeadStageType.Open;
            lead.ClosedAt = lead.IsClosed ? DateTime.UtcNow : null;
            await _db.SaveChangesAsync(ct);
            return LeadResult.Ok(leadId);
        }

        public Task<LeadResult> ReopenAsync(int leadId, int? stageId, LeadScope scope, string actorUserId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<LeadResult> SetTagsAsync(int leadId, IReadOnlyCollection<int> tagIds, LeadScope scope, string actorUserId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<LeadResult> SetTemperatureAsync(int leadId, LeadTemperature temperature, LeadScope scope, string actorUserId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<LeadBulkResult> BulkAsync(LeadBulkRequest request, LeadScope scope, string actorUserId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<LeadBoard> GetBoardAsync(LeadSearchQuery filter, LeadScope scope, int perColumn = 30, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<LeadSavedView>> GetSavedViewsAsync(string userId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<LeadResult> SaveViewAsync(LeadSavedView view, string userId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<LeadResult> DeleteViewAsync(int viewId, string userId, CancellationToken ct = default) => throw new NotSupportedException();
    }

    private sealed class Harness : IDisposable
    {
        public required BakkahWebFactory Factory { get; init; }
        public required IServiceScope Scope { get; init; }
        public required ApplicationDbContext Db { get; init; }
        public required ILeadScoringService Scoring { get; init; }
        public required ILeadReportService Reports { get; init; }
        public required FakeBookings Bookings { get; init; }
        public required LeadConversionService Conversion { get; init; }
        public int SourceId { get; init; }
        public int NewStageId { get; init; }
        public int WonStageId { get; init; }
        public int LostStageId { get; init; }
        private int _n;

        public async Task<Lead> AddLeadAsync(string? owner, Action<Lead>? tweak = null)
        {
            _n++;
            var lead = new Lead
            {
                ReferenceNo = "LD-I-" + _n, Name = "Lead " + _n, OwnerUserId = owner, SourceId = SourceId, StageId = NewStageId,
                CreatedAt = DateTime.UtcNow, Phone = "0171200000" + _n, NormalizedPhone = LeadNormalizer.NormalizePhone("0171200000" + _n)
            };
            tweak?.Invoke(lead);
            var wantedCreatedAt = lead.CreatedAt;
            Db.Leads.Add(lead);
            await Db.SaveChangesAsync();
            // The DbContext stamps CreatedAt on insert; restore the value the test asked for.
            if (lead.CreatedAt != wantedCreatedAt)
            {
                lead.CreatedAt = wantedCreatedAt;
                await Db.SaveChangesAsync();
            }
            return lead;
        }

        public void Dispose()
        {
            Scope.Dispose();
            Factory.Dispose();
        }
    }

    private static async Task<Harness> StartAsync()
    {
        var factory = new BakkahWebFactory();
        await factory.SeedAsync();
        var scope = factory.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var db = sp.GetRequiredService<ApplicationDbContext>();
        var bookings = new FakeBookings();

        var conversion = new LeadConversionService(db, sp.GetRequiredService<UserManager<ApplicationUser>>(), bookings, null!, null!,
            new FakePipeline(db), sp.GetRequiredService<ILeadActivityService>(), sp.GetRequiredService<IAuditLogService>(),
            NullLogger<LeadConversionService>.Instance);

        var stages = await db.LeadStages.ToListAsync();
        return new Harness
        {
            Factory = factory,
            Scope = scope,
            Db = db,
            Scoring = sp.GetRequiredService<ILeadScoringService>(),
            Reports = sp.GetRequiredService<ILeadReportService>(),
            Bookings = bookings,
            Conversion = conversion,
            SourceId = (await db.LeadSources.FirstAsync()).Id,
            NewStageId = stages.First(s => s.IsDefault).Id,
            WonStageId = stages.First(s => s.Type == LeadStageType.Won).Id,
            LostStageId = stages.First(s => s.Type == LeadStageType.Lost).Id
        };
    }

    // ---------------------------------------------------------------- scoring

    [Fact]
    public async Task Score_is_the_sum_of_matching_rules_clamped_and_recomputing_changes_nothing()
    {
        using var h = await StartAsync();
        h.Db.LeadScoreRules.AddRange(
            new LeadScoreRule { NameEn = "Has phone", Condition = LeadScoreCondition.HasPhone, Points = 10 },
            new LeadScoreRule { NameEn = "Wants to buy", Condition = LeadScoreCondition.InterestTypeIs, Param = "BuyProperty", Points = 20 },
            new LeadScoreRule { NameEn = "Budget", Condition = LeadScoreCondition.BudgetAtLeast, Param = "1000000", Points = 15 },
            new LeadScoreRule { NameEn = "Inactive", Condition = LeadScoreCondition.HasEmail, Points = 50, IsActive = false });
        await h.Db.SaveChangesAsync();
        var lead = await h.AddLeadAsync("u1", l => { l.InterestType = LeadInterestType.BuyProperty; l.BudgetMax = 2000000m; });

        var first = await h.Scoring.ScoreAsync(lead.Id, LeadScoreTrigger.Created);
        Assert.Equal(45, first.Score);
        Assert.Equal(45, first.Delta);
        Assert.Equal(LeadTemperature.Warm, first.Temperature);
        Assert.Contains("Wants to buy", first.AppliedRuleNames);
        Assert.DoesNotContain("Inactive", first.AppliedRuleNames);

        var again = await h.Scoring.ScoreAsync(lead.Id, LeadScoreTrigger.Recompute);
        Assert.Equal(45, again.Score);
        Assert.Equal(0, again.Delta);
        Assert.Equal(1, await h.Db.LeadActivities.CountAsync(a => a.LeadId == lead.Id && a.Type == LeadActivityType.ScoreChanged));
    }

    [Fact]
    public async Task Repeating_rules_respect_their_cap_and_duplicates_add_the_configured_bump()
    {
        using var h = await StartAsync();
        h.Db.LeadScoreRules.Add(new LeadScoreRule { NameEn = "Calls", Condition = LeadScoreCondition.ActivityLogged, Points = 5, MaxApplications = 2 });
        await h.Db.SaveChangesAsync();
        var lead = await h.AddLeadAsync("u1", l => l.DuplicateCount = 2);
        var activities = h.Scope.ServiceProvider.GetRequiredService<ILeadActivityService>();
        for (var i = 0; i < 4; i++)
            await activities.AddAsync(new LeadActivityRequest { LeadId = lead.Id, Type = LeadActivityType.Call, ActorUserId = "u1" });

        var result = await h.Scoring.ScoreAsync(lead.Id, LeadScoreTrigger.ActivityLogged);
        var bump = (await h.Scope.ServiceProvider.GetRequiredService<ILeadSettingsService>().GetAsync()).DuplicateScoreBump;
        Assert.Equal(10 + 2 * bump, result.Score);
    }

    [Fact]
    public async Task Manual_override_is_never_overwritten_until_it_is_cleared()
    {
        using var h = await StartAsync();
        h.Db.LeadScoreRules.Add(new LeadScoreRule { NameEn = "Has phone", Condition = LeadScoreCondition.HasPhone, Points = 10 });
        await h.Db.SaveChangesAsync();
        var lead = await h.AddLeadAsync("u1");
        var scope = LeadScope.Own("u1");

        Assert.True((await h.Scoring.SetManualAsync(lead.Id, 90, null, false, scope, "u1")).Success);
        var manual = await h.Db.Leads.AsNoTracking().FirstAsync(l => l.Id == lead.Id);
        Assert.True(manual.ScoreIsManual);
        Assert.Equal(90, manual.Score);
        Assert.Equal(LeadTemperature.Hot, manual.Temperature);

        var skipped = await h.Scoring.ScoreAsync(lead.Id, LeadScoreTrigger.Recompute);
        Assert.Equal(90, skipped.Score);
        Assert.Equal(0, await h.Scoring.RecomputeAllAsync());

        Assert.True((await h.Scoring.SetManualAsync(lead.Id, null, null, true, scope, "u1")).Success);
        var auto = await h.Db.Leads.AsNoTracking().FirstAsync(l => l.Id == lead.Id);
        Assert.False(auto.ScoreIsManual);
        Assert.Equal(10, auto.Score);
    }

    [Fact]
    public async Task Manual_score_follows_scope_and_range_rules()
    {
        using var h = await StartAsync();
        var theirs = await h.AddLeadAsync("u2");

        var denied = await h.Scoring.SetManualAsync(theirs.Id, 50, null, false, LeadScope.Own("u1"), "u1");
        Assert.False(denied.Success);
        Assert.Equal("leads.err.notFound", denied.ErrorKey);

        var mine = await h.AddLeadAsync("u1");
        Assert.Equal("leads.insights.err.scoreRange", (await h.Scoring.SetManualAsync(mine.Id, 101, null, false, LeadScope.Own("u1"), "u1")).ErrorKey);
        Assert.Equal("leads.insights.err.nothingToSet", (await h.Scoring.SetManualAsync(mine.Id, null, null, false, LeadScope.Own("u1"), "u1")).ErrorKey);
    }

    [Fact]
    public async Task Rules_validate_their_parameter_and_deleted_rules_stop_scoring()
    {
        using var h = await StartAsync();
        Assert.Equal("leads.insights.err.nameRequired",
            (await h.Scoring.SaveRuleAsync(new LeadScoreRule { NameEn = " ", Condition = LeadScoreCondition.HasPhone, Points = 5 }, "admin")).ErrorKey);
        Assert.Equal("leads.insights.err.paramRequired",
            (await h.Scoring.SaveRuleAsync(new LeadScoreRule { NameEn = "x", Condition = LeadScoreCondition.SourceIs, Points = 5 }, "admin")).ErrorKey);
        Assert.Equal("leads.insights.err.budgetInvalid",
            (await h.Scoring.SaveRuleAsync(new LeadScoreRule { NameEn = "x", Condition = LeadScoreCondition.BudgetAtLeast, Param = "abc", Points = 5 }, "admin")).ErrorKey);
        Assert.Equal("leads.insights.err.pointsRange",
            (await h.Scoring.SaveRuleAsync(new LeadScoreRule { NameEn = "x", Condition = LeadScoreCondition.HasPhone, Points = 0 }, "admin")).ErrorKey);

        Assert.True((await h.Scoring.SaveRuleAsync(new LeadScoreRule { NameEn = "Phone", Condition = LeadScoreCondition.HasPhone, Points = 7 }, "admin")).Success);
        var rule = (await h.Scoring.GetRulesAsync()).Single();
        Assert.Equal(1, rule.MaxApplications);

        var lead = await h.AddLeadAsync("u1");
        Assert.Equal(7, (await h.Scoring.ScoreAsync(lead.Id, LeadScoreTrigger.Created)).Score);
        Assert.True((await h.Scoring.DeleteRuleAsync(rule.Id, "admin")).Success);
        Assert.Empty(await h.Scoring.GetRulesAsync());
        Assert.Equal(0, (await h.Scoring.ScoreAsync(lead.Id, LeadScoreTrigger.Recompute)).Score);
    }

    // ---------------------------------------------------------------- conversion

    private static LeadConvertToBooking BookingRequest(int leadId) => new(leadId, 5, BookingPaymentMode.Full);

    [Fact]
    public async Task Converting_creates_the_account_and_the_booking_then_marks_the_lead_won_and_linked()
    {
        using var h = await StartAsync();
        var lead = await h.AddLeadAsync("u1", l => { l.Email = "buyer@example.test"; l.NormalizedEmail = "buyer@example.test"; l.Name = "Rahim Uddin"; });

        var result = await h.Conversion.ConvertToBookingAsync(BookingRequest(lead.Id), true, LeadScope.Own("u1"), "u1");

        Assert.True(result.Success, result.ErrorKey);
        Assert.Equal(77, result.TargetId);
        Assert.Equal("BK-77", result.TargetReference);
        var saved = await h.Db.Leads.AsNoTracking().FirstAsync(l => l.Id == lead.Id);
        Assert.Equal(77, saved.ConvertedBookingId);
        Assert.NotNull(saved.ConvertedAt);
        Assert.Equal(h.WonStageId, saved.StageId);
        Assert.True(saved.IsClosed);
        Assert.False(string.IsNullOrEmpty(saved.UserId));
        var user = await h.Db.Users.AsNoTracking().FirstAsync(u => u.Id == saved.UserId);
        Assert.Equal("buyer@example.test", user.Email);
        Assert.Equal(saved.UserId, h.Bookings.LastRequest!.UserId);
        Assert.Equal("Rahim Uddin", h.Bookings.LastRequest.ContactName);
        Assert.Contains(await h.Db.LeadActivities.AsNoTracking().Where(a => a.LeadId == lead.Id).Select(a => a.Type).ToListAsync(), t => t == LeadActivityType.Converted);

        var twice = await h.Conversion.ConvertToBookingAsync(BookingRequest(lead.Id), true, LeadScope.Own("u1"), "u1");
        Assert.False(twice.Success);
        Assert.Equal(1, h.Bookings.Created);
    }

    [Fact]
    public async Task A_refused_booking_leaves_the_lead_untouched()
    {
        using var h = await StartAsync();
        h.Bookings.Succeed = false;
        var lead = await h.AddLeadAsync("u1", l => { l.Email = "buyer2@example.test"; l.NormalizedEmail = "buyer2@example.test"; });

        var result = await h.Conversion.ConvertToBookingAsync(BookingRequest(lead.Id), true, LeadScope.Own("u1"), "u1");

        Assert.False(result.Success);
        Assert.Equal("leads.insights.err.serviceFailed", result.ErrorKey);
        Assert.Equal("property not available", result.ServiceError);
        var saved = await h.Db.Leads.AsNoTracking().FirstAsync(l => l.Id == lead.Id);
        Assert.Null(saved.ConvertedBookingId);
        Assert.Null(saved.ConvertedAt);
        Assert.False(saved.IsClosed);
        Assert.Equal(h.NewStageId, saved.StageId);
    }

    [Fact]
    public async Task Conversion_needs_visibility_an_email_for_the_account_and_a_confirmed_existing_account()
    {
        using var h = await StartAsync();
        var theirs = await h.AddLeadAsync("u2", l => { l.Email = "x@example.test"; l.NormalizedEmail = "x@example.test"; });
        var outside = await h.Conversion.ConvertToBookingAsync(BookingRequest(theirs.Id), true, LeadScope.Own("u1"), "u1");
        Assert.Equal("leads.err.notFound", outside.ErrorKey);

        var noEmail = await h.AddLeadAsync("u1");
        Assert.Equal("leads.insights.err.needEmailForAccount", (await h.Conversion.ConvertToBookingAsync(BookingRequest(noEmail.Id), true, LeadScope.Own("u1"), "u1")).ErrorKey);

        h.Db.Users.Add(new ApplicationUser { Id = "cust1", UserName = "held@example.test", NormalizedUserName = "HELD@EXAMPLE.TEST", Email = "held@example.test", NormalizedEmail = "HELD@EXAMPLE.TEST", EmailConfirmed = false, IsActive = true });
        await h.Db.SaveChangesAsync();
        var unconfirmed = await h.AddLeadAsync("u1", l => { l.Email = "held@example.test"; l.NormalizedEmail = "held@example.test"; });
        var blocked = await h.Conversion.ConvertToBookingAsync(BookingRequest(unconfirmed.Id), true, LeadScope.Own("u1"), "u1");
        Assert.Equal("leads.insights.err.accountUnconfirmed", blocked.ErrorKey);
        Assert.Equal(0, h.Bookings.Created);
        var preview = await h.Conversion.PreviewAccountAsync(unconfirmed.Id, LeadScope.Own("u1"));
        Assert.Equal(LeadAccountState.Unconfirmed, preview.State);
    }

    [Fact]
    public async Task Registration_links_only_leads_of_a_confirmed_email_and_never_steals_a_linked_lead()
    {
        using var h = await StartAsync();
        h.Db.Users.AddRange(
            new ApplicationUser { Id = "ok", UserName = "ok@example.test", NormalizedUserName = "OK@EXAMPLE.TEST", Email = "ok@example.test", EmailConfirmed = true, IsActive = true },
            new ApplicationUser { Id = "nope", UserName = "nope@example.test", NormalizedUserName = "NOPE@EXAMPLE.TEST", Email = "nope@example.test", EmailConfirmed = false, IsActive = true });
        await h.Db.SaveChangesAsync();
        var a = await h.AddLeadAsync("u1", l => { l.Email = "OK@example.test"; l.NormalizedEmail = "ok@example.test"; });
        var b = await h.AddLeadAsync("u1", l => { l.Email = "nope@example.test"; l.NormalizedEmail = "nope@example.test"; });
        var already = await h.AddLeadAsync("u1", l => { l.Email = "ok@example.test"; l.NormalizedEmail = "ok@example.test"; l.UserId = "someone-else"; l.IsClosed = true; });

        Assert.Equal(1, await h.Conversion.LinkUserAccountAsync("ok", "ok@example.test", null));
        Assert.Equal(0, await h.Conversion.LinkUserAccountAsync("nope", "nope@example.test", null));
        // a different email in the arguments can only narrow, never widen
        Assert.Equal(0, await h.Conversion.LinkUserAccountAsync("ok", "other@example.test", null));

        Assert.Equal("ok", (await h.Db.Leads.AsNoTracking().FirstAsync(l => l.Id == a.Id)).UserId);
        Assert.Null((await h.Db.Leads.AsNoTracking().FirstAsync(l => l.Id == b.Id)).UserId);
        Assert.Equal("someone-else", (await h.Db.Leads.AsNoTracking().FirstAsync(l => l.Id == already.Id)).UserId);
        Assert.Contains(await h.Db.LeadActivities.AsNoTracking().Where(x => x.LeadId == a.Id).Select(x => x.Type).ToListAsync(), t => t == LeadActivityType.UserLinked);
    }

    // ---------------------------------------------------------------- reports

    [Fact]
    public async Task Reports_only_describe_leads_inside_the_scope()
    {
        using var h = await StartAsync();
        await h.AddLeadAsync("u1");
        await h.AddLeadAsync("u1", l => { l.StageId = h.WonStageId; l.IsClosed = true; l.ClosedAt = DateTime.UtcNow; l.ExpectedValue = 1000m; });
        await h.AddLeadAsync("u2");
        await h.AddLeadAsync("u2", l => { l.StageId = h.LostStageId; l.IsClosed = true; l.ClosedAt = DateTime.UtcNow; });
        var filter = new LeadReportFilter();

        var own = await h.Reports.GetSummaryAsync(filter, LeadScope.Own("u1"));
        Assert.Equal(2, own.Total);
        Assert.Equal(1, own.Won);
        Assert.Equal(1, own.Open);
        Assert.Equal(1000m, own.WonValue);
        Assert.Equal(100m, own.WinRate);

        var all = await h.Reports.GetSummaryAsync(filter, LeadScope.All("boss"));
        Assert.Equal(4, all.Total);
        Assert.Equal(1, all.Lost);
        Assert.Equal(50m, all.WinRate);

        var none = await h.Reports.GetSummaryAsync(filter, LeadScope.None("nobody"));
        Assert.Equal(0, none.Total);
        Assert.Empty(await h.Reports.GetConversionAsync(LeadReportDimension.Source, filter, LeadScope.None("nobody")));
        Assert.Empty(await h.Reports.GetLostReasonsAsync(filter, LeadScope.Own("u1")));
        Assert.Single(await h.Reports.GetLostReasonsAsync(filter, LeadScope.All("boss")));
    }

    [Fact]
    public async Task Funnel_counts_every_stage_a_lead_reached_including_leads_lost_later()
    {
        using var h = await StartAsync();
        var stages = await h.Db.LeadStages.OrderBy(s => s.SortOrder).ToListAsync();
        var contacted = stages.First(s => s.Code == "contacted");
        var activities = h.Scope.ServiceProvider.GetRequiredService<ILeadActivityService>();

        var stayedNew = await h.AddLeadAsync("u1");
        var contactedLead = await h.AddLeadAsync("u1", l => l.StageId = contacted.Id);
        await activities.AddAsync(new LeadActivityRequest { LeadId = contactedLead.Id, Type = LeadActivityType.StageChanged, FromStageId = h.NewStageId, ToStageId = contacted.Id });
        var lostAfterContact = await h.AddLeadAsync("u1", l => { l.StageId = h.LostStageId; l.IsClosed = true; l.ClosedAt = DateTime.UtcNow; });
        await activities.AddAsync(new LeadActivityRequest { LeadId = lostAfterContact.Id, Type = LeadActivityType.StageChanged, FromStageId = h.NewStageId, ToStageId = contacted.Id });
        await activities.AddAsync(new LeadActivityRequest { LeadId = lostAfterContact.Id, Type = LeadActivityType.StageChanged, FromStageId = contacted.Id, ToStageId = h.LostStageId });

        var funnel = await h.Reports.GetFunnelAsync(new LeadReportFilter(), LeadScope.All("boss"));
        var newRow = funnel.First(r => r.StageId == h.NewStageId);
        var contactedRow = funnel.First(r => r.StageId == contacted.Id);
        Assert.Equal(1, newRow.Count);
        Assert.Equal(3, newRow.Reached);
        Assert.Equal(1, contactedRow.Count);
        Assert.Equal(2, contactedRow.Reached);
        Assert.Equal(66.7m, contactedRow.ConversionFromPrevious);
        Assert.Equal(1, funnel.First(r => r.StageId == h.LostStageId).Count);
        Assert.NotEqual(0, stayedNew.Id);
    }

    [Fact]
    public async Task Aging_and_forecast_only_use_open_leads_and_the_stage_win_probability()
    {
        using var h = await StartAsync();
        var qualified = await h.Db.LeadStages.FirstAsync(s => s.Code == "qualified");
        qualified.WinProbability = 40;
        await h.Db.SaveChangesAsync();
        await h.AddLeadAsync("u1", l => { l.StageId = qualified.Id; l.ExpectedValue = 1000m; l.CreatedAt = DateTime.UtcNow.AddDays(-20); });
        await h.AddLeadAsync("u1", l => { l.StageId = h.WonStageId; l.IsClosed = true; l.ExpectedValue = 9999m; });

        var forecast = await h.Reports.GetForecastAsync(new LeadReportFilter(), LeadScope.All("boss"));
        var row = forecast.Single(r => r.StageId == qualified.Id);
        Assert.Equal(1, row.Count);
        Assert.Equal(1000m, row.Value);
        Assert.Equal(400m, row.WeightedValue);
        Assert.DoesNotContain(forecast, r => r.StageId == h.WonStageId);

        var aging = await h.Reports.GetAgingAsync(new LeadReportFilter(), LeadScope.All("boss"));
        Assert.Equal(1, aging.Sum(b => b.Count));
        Assert.Equal(1, aging.Single(b => b.FromDays == 15).Count);
    }

    [Fact]
    public async Task Response_time_measures_first_response_and_the_sla_state()
    {
        using var h = await StartAsync();
        var created = DateTime.UtcNow.AddHours(-5);
        await h.AddLeadAsync("u1", l => { l.CreatedAt = created; l.FirstResponseAt = created.AddMinutes(10); l.SlaDueAt = created.AddMinutes(30); });
        await h.AddLeadAsync("u1", l => { l.CreatedAt = created; l.FirstResponseAt = created.AddMinutes(90); l.SlaDueAt = created.AddMinutes(30); });
        await h.AddLeadAsync("u1", l => l.CreatedAt = created);

        var r = await h.Reports.GetResponseTimeAsync(new LeadReportFilter(), LeadScope.All("boss"));
        Assert.Equal(2, r.Measured);
        Assert.Equal(50d, r.AverageMinutes);
        Assert.Equal(1, r.WithinSla);
        Assert.Equal(1, r.BreachedSla);
        Assert.Equal(1, r.SlaOff);
    }
}
