using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Infrastructure.Data;
using BakkahHolding.Infrastructure.Services.Leads.Insights;

namespace BakkahHolding.Tests;

/// <summary>
/// LT2: lead to booking / lease / service request conversion. The target service is faked (it records what it was asked), the lead
/// services are real. Both directions of the link are checked: Lead.Converted*Id and the lead reference carried into the target notes.
/// </summary>
public class LT2ConversionTests
{
    private sealed class Rig : IDisposable
    {
        public Rig(LT2World world) => World = world;
        public LT2World World { get; }
        public LeadConversionService Service { get; set; } = null!;
        public List<string> Calls { get; } = new();
        public bool BookingSucceeds { get; set; } = true;
        public CreateBookingRequest? Booking { get; set; }
        public CreateLeaseRequest? Lease { get; set; }
        public SubmitServiceRequest? Submitted { get; set; }
        public void Dispose() => World.Dispose();
    }

    private static async Task<Rig> StartAsync(bool realPipeline = true)
    {
        var w = await LT2World.StartAsync();
        var rig = new Rig(w);

        var bookings = LT2Proxy.Create<IBookingService>((m, a) =>
        {
            rig.Calls.Add("booking." + m.Name);
            switch (m.Name)
            {
                case nameof(IBookingService.CreateAsync):
                    var request = (CreateBookingRequest)a![0]!;
                    rig.Booking = request;
                    return rig.BookingSucceeds
                        ? new BookingResult(true, new Booking { Id = 501, ReferenceNo = "BK-501", PropertyId = request.PropertyId, UserId = request.UserId, TotalPrice = 2_500_000m }, null)
                        : BookingResult.Fail("property not available");
                case nameof(IBookingService.CancelAsync):
                    return new BookingResult(true, null, null);
                default:
                    throw new NotSupportedException(m.Name);
            }
        });

        var leases = LT2Proxy.Create<ILeaseService>((m, a) =>
        {
            rig.Calls.Add("lease." + m.Name);
            switch (m.Name)
            {
                case nameof(ILeaseService.CreateAsync):
                    rig.Lease = (CreateLeaseRequest)a![0]!;
                    return new LeaseResult(true, new Lease { Id = 601 }, null);
                case nameof(ILeaseService.EndAsync):
                    return new LeaseResult(true, null, null);
                default:
                    throw new NotSupportedException(m.Name);
            }
        });

        var requests = LT2Proxy.Create<IServiceRequestService>((m, a) =>
        {
            rig.Calls.Add("service." + m.Name);
            switch (m.Name)
            {
                case nameof(IServiceRequestService.SubmitAsync):
                    rig.Submitted = (SubmitServiceRequest)a![0]!;
                    return new ServiceRequestResult(true, new ServiceRequest { Id = 701, ReferenceNo = "SR-701" }, null);
                case nameof(IServiceRequestService.CancelAsync):
                    return new ServiceRequestResult(true, null, null);
                default:
                    throw new NotSupportedException(m.Name);
            }
        });

        var sp = w.Sp;
        ILeadPipelineService pipeline = realPipeline
            ? sp.GetRequiredService<ILeadPipelineService>()
            : LT2Proxy.Create<ILeadPipelineService>((m, a) =>
            {
                rig.Calls.Add("pipeline." + m.Name);
                return LeadResult.Fail("leads.err.saveConflict");
            });

        rig.Service = new LeadConversionService(w.Db, sp.GetRequiredService<UserManager<ApplicationUser>>(), bookings, leases, requests,
            pipeline, sp.GetRequiredService<ILeadActivityService>(), sp.GetRequiredService<IAuditLogService>(),
            NullLogger<LeadConversionService>.Instance);
        return rig;
    }

    private static async Task<Lead> OpenLeadAsync(Rig rig, string tag, string owner, Action<Lead>? tweak = null) =>
        await rig.World.AddLeadAsync(tag, owner, l =>
        {
            l.Name = "Rahim Uddin";
            l.Email = tag.ToLowerInvariant() + ".buyer@example.test";
            l.NormalizedEmail = l.Email;
            tweak?.Invoke(l);
        });

    private static async Task<string> AgentAsync(LT2World w, string label = "agent") =>
        await w.UserAsync(label, BakkahHolding.Domain.Constants.Permissions.Leads.ViewOwn, BakkahHolding.Domain.Constants.Permissions.Leads.Edit,
            BakkahHolding.Domain.Constants.Permissions.Leads.Convert);

    // ------------------------------------------------------------------------------------------ booking

    [Fact]
    public async Task Booking_conversion_creates_the_account_marks_the_lead_won_and_links_both_ways()
    {
        using var rig = await StartAsync();
        var w = rig.World;
        var agent = await AgentAsync(w);
        var lead = await OpenLeadAsync(rig, "B1", agent, l => { l.InterestType = LeadInterestType.BuyProperty; l.ExpectedValue = null; });

        var result = await rig.Service.ConvertToBookingAsync(
            new LeadConvertToBooking(lead.Id, 42, BookingPaymentMode.Full, Notes: "walk-in buyer"), true, LeadScope.Own(agent), agent);

        Assert.True(result.Success, result.ErrorKey);
        Assert.Equal(501, result.TargetId);
        Assert.Equal("BK-501", result.TargetReference);
        Assert.Equal(lead.Id, result.LeadId);

        // lead side of the link
        var after = await w.FreshAsync(lead.Id);
        Assert.Equal(501, after.ConvertedBookingId);
        Assert.NotNull(after.ConvertedAt);
        Assert.Equal(w.WonStageId, after.StageId);
        Assert.True(after.IsClosed);
        Assert.False(string.IsNullOrEmpty(after.UserId));
        Assert.Equal(42, after.PropertyId);
        Assert.Equal(2_500_000m, after.ExpectedValue);

        // the customer account was created from the lead and received the booking
        var user = await w.Db.Users.AsNoTracking().SingleAsync(u => u.Id == after.UserId);
        Assert.Equal(lead.Email, user.Email);
        Assert.Equal(after.UserId, rig.Booking!.UserId);

        // target side of the link: contact + interest + the lead reference travel into the booking
        Assert.Equal(42, rig.Booking.PropertyId);
        Assert.Equal("Rahim Uddin", rig.Booking.ContactName);
        Assert.Equal(lead.Phone, rig.Booking.ContactPhone);
        Assert.Equal(lead.Email, rig.Booking.ContactEmail);
        Assert.Contains(lead.ReferenceNo, rig.Booking.Notes);
        Assert.Contains("walk-in buyer", rig.Booking.Notes);

        var activity = await w.Db.LeadActivities.AsNoTracking().SingleAsync(a => a.LeadId == lead.Id && a.Type == LeadActivityType.Converted);
        Assert.Equal(agent, activity.ActorUserId);
        Assert.Contains("BK-501", activity.Title);
    }

    [Fact]
    public async Task A_lead_converts_only_once()
    {
        using var rig = await StartAsync();
        var agent = await AgentAsync(rig.World);
        var lead = await OpenLeadAsync(rig, "B2", agent);
        var scope = LeadScope.Own(agent);

        Assert.True((await rig.Service.ConvertToBookingAsync(new LeadConvertToBooking(lead.Id, 1, BookingPaymentMode.Full), true, scope, agent)).Success);

        var again = await rig.Service.ConvertToBookingAsync(new LeadConvertToBooking(lead.Id, 1, BookingPaymentMode.Full), true, scope, agent);
        Assert.False(again.Success);
        Assert.Equal(1, rig.Calls.Count(c => c == "booking.CreateAsync"));

        var lease = await rig.Service.ConvertToLeaseAsync(
            new LeadConvertToLease(lead.Id, 1, DateTime.UtcNow.Date, null, 20000m, 40000m, 5), true, scope, agent);
        Assert.False(lease.Success);
        Assert.DoesNotContain("lease.CreateAsync", rig.Calls);
    }

    [Fact]
    public async Task A_refused_conversion_does_not_leave_a_new_customer_account_behind()
    {
        using var rig = await StartAsync();
        var w = rig.World;
        var agent = await AgentAsync(w);
        var lead = await OpenLeadAsync(rig, "B3a", agent);
        var email = (await w.FreshAsync(lead.Id)).NormalizedEmail!;
        Assert.Null(await w.Db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.NormalizedEmail == email.ToUpperInvariant()));
        rig.BookingSucceeds = false;

        var result = await rig.Service.ConvertToBookingAsync(new LeadConvertToBooking(lead.Id, 9, BookingPaymentMode.Full), true, LeadScope.Own(agent), agent);

        Assert.False(result.Success);
        w.Db.ChangeTracker.Clear();
        Assert.Null(await w.Db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.NormalizedEmail == email.ToUpperInvariant()));
    }

    [Fact]
    public async Task A_refused_booking_leaves_the_lead_untouched()
    {
        using var rig = await StartAsync();
        var w = rig.World;
        var agent = await AgentAsync(w);
        var lead = await OpenLeadAsync(rig, "B3", agent);
        rig.BookingSucceeds = false;

        var result = await rig.Service.ConvertToBookingAsync(new LeadConvertToBooking(lead.Id, 9, BookingPaymentMode.Full), true, LeadScope.Own(agent), agent);

        Assert.False(result.Success);
        Assert.Equal("leads.insights.err.serviceFailed", result.ErrorKey);
        Assert.Equal("property not available", result.ServiceError);
        var after = await w.FreshAsync(lead.Id);
        Assert.Null(after.ConvertedBookingId);
        Assert.Null(after.ConvertedAt);
        Assert.Equal(w.NewStageId, after.StageId);
        Assert.False(after.IsClosed);
        Assert.Null(after.PropertyId);
        Assert.Equal(0, await w.Db.LeadActivities.CountAsync(a => a.LeadId == lead.Id && a.Type == LeadActivityType.Converted));
    }

    [Fact]
    public async Task When_moving_to_won_fails_the_created_booking_is_cancelled_and_the_lead_is_restored()
    {
        using var rig = await StartAsync(realPipeline: false);
        var w = rig.World;
        var agent = await AgentAsync(w);
        var lead = await OpenLeadAsync(rig, "B4", agent);

        var result = await rig.Service.ConvertToBookingAsync(new LeadConvertToBooking(lead.Id, 9, BookingPaymentMode.Full), true, LeadScope.Own(agent), agent);

        Assert.False(result.Success);
        Assert.Contains("booking.CancelAsync", rig.Calls);
        var after = await w.FreshAsync(lead.Id);
        Assert.Null(after.ConvertedBookingId);
        Assert.Null(after.ConvertedAt);
        Assert.Null(after.PropertyId);
        Assert.False(after.IsClosed);
        Assert.Equal(w.NewStageId, after.StageId);
    }

    // ------------------------------------------------------------------------------------------ lease and service

    [Fact]
    public async Task Lease_conversion_links_the_lease_and_carries_the_tenant_and_reference()
    {
        using var rig = await StartAsync();
        var w = rig.World;
        var agent = await AgentAsync(w);
        var lead = await OpenLeadAsync(rig, "L1", agent, l => l.InterestType = LeadInterestType.Unknown);

        var result = await rig.Service.ConvertToLeaseAsync(
            new LeadConvertToLease(lead.Id, 12, new DateTime(2027, 1, 1), new DateTime(2027, 12, 31), 25000m, 50000m, 5, "family of four"),
            true, LeadScope.Own(agent), agent);

        Assert.True(result.Success, result.ErrorKey);
        Assert.Equal(601, result.TargetId);
        Assert.Equal("LS-601", result.TargetReference);

        var after = await w.FreshAsync(lead.Id);
        Assert.Equal(601, after.ConvertedLeaseId);
        Assert.Null(after.ConvertedBookingId);
        Assert.Equal(LeadInterestType.RentProperty, after.InterestType);
        Assert.Equal(12, after.PropertyId);
        Assert.Equal(300000m, after.ExpectedValue); // one year of rent
        Assert.Equal(w.WonStageId, after.StageId);
        Assert.Equal(after.UserId, rig.Lease!.TenantUserId);
        Assert.Equal(25000m, rig.Lease.MonthlyRent);
        Assert.Contains(lead.ReferenceNo, rig.Lease.Notes);
    }

    [Theory]
    [InlineData(0, 40000, 5)]
    [InlineData(-5, 40000, 5)]
    [InlineData(20000, -1, 5)]
    [InlineData(20000, 40000, 0)]
    [InlineData(20000, 40000, 31)]
    public async Task Invalid_lease_terms_are_refused_before_anything_is_created(int rent, int deposit, int dueDay)
    {
        using var rig = await StartAsync();
        var agent = await AgentAsync(rig.World);
        var lead = await OpenLeadAsync(rig, "L2", agent);

        var result = await rig.Service.ConvertToLeaseAsync(
            new LeadConvertToLease(lead.Id, 1, DateTime.UtcNow.Date, null, rent, deposit, dueDay), true, LeadScope.Own(agent), agent);

        Assert.False(result.Success);
        Assert.Equal("leads.insights.err.leaseInvalid", result.ErrorKey);
        Assert.DoesNotContain("lease.CreateAsync", rig.Calls);
        Assert.Null((await rig.World.FreshAsync(lead.Id)).ConvertedLeaseId);
    }

    [Fact]
    public async Task A_lease_that_ends_before_it_starts_is_refused()
    {
        using var rig = await StartAsync();
        var agent = await AgentAsync(rig.World);
        var lead = await OpenLeadAsync(rig, "L3", agent);

        var result = await rig.Service.ConvertToLeaseAsync(
            new LeadConvertToLease(lead.Id, 1, new DateTime(2027, 6, 1), new DateTime(2027, 1, 1), 20000m, 0m, 5), true, LeadScope.Own(agent), agent);
        Assert.Equal("leads.insights.err.leaseInvalid", result.ErrorKey);
    }

    [Fact]
    public async Task Service_request_conversion_links_the_request_and_carries_contact_and_reference()
    {
        using var rig = await StartAsync();
        var w = rig.World;
        var agent = await AgentAsync(w);
        var lead = await OpenLeadAsync(rig, "S1", agent, l => l.PropertyId = 33);

        var result = await rig.Service.ConvertToServiceRequestAsync(
            new LeadConvertToServiceRequest(lead.Id, 9, "House 4, Road 2", null, "deep clean"), true, LeadScope.Own(agent), agent);

        Assert.True(result.Success, result.ErrorKey);
        Assert.Equal(701, result.TargetId);
        Assert.Equal("SR-701", result.TargetReference);

        var after = await w.FreshAsync(lead.Id);
        Assert.Equal(701, after.ConvertedServiceRequestId);
        Assert.Equal(9, after.ServiceItemId);
        Assert.Equal(LeadInterestType.Service, after.InterestType);
        Assert.Equal(w.WonStageId, after.StageId);

        var sent = rig.Submitted!;
        Assert.Equal(9, sent.ServiceItemId);
        Assert.Equal(after.UserId, sent.UserId);
        Assert.Equal("Rahim Uddin", sent.ContactName);
        Assert.Equal(lead.Phone, sent.ContactPhone);
        Assert.Equal(lead.Email, sent.ContactEmail);
        Assert.Equal("House 4, Road 2", sent.Address);
        Assert.Equal(33, sent.PropertyId);
        Assert.Contains(lead.ReferenceNo, sent.Notes);
    }

    [Fact]
    public async Task Each_conversion_type_sets_only_its_own_link()
    {
        using var rig = await StartAsync();
        var w = rig.World;
        var agent = await AgentAsync(w);
        var scope = LeadScope.Own(agent);
        var b = await OpenLeadAsync(rig, "T1", agent);
        var l = await OpenLeadAsync(rig, "T2", agent);
        var s = await OpenLeadAsync(rig, "T3", agent);

        Assert.True((await rig.Service.ConvertToBookingAsync(new LeadConvertToBooking(b.Id, 1, BookingPaymentMode.Full), true, scope, agent)).Success);
        Assert.True((await rig.Service.ConvertToLeaseAsync(new LeadConvertToLease(l.Id, 1, DateTime.UtcNow.Date, null, 1000m, 0m, 1), true, scope, agent)).Success);
        Assert.True((await rig.Service.ConvertToServiceRequestAsync(new LeadConvertToServiceRequest(s.Id, 1), true, scope, agent)).Success);

        var fb = await w.FreshAsync(b.Id);
        var fl = await w.FreshAsync(l.Id);
        var fs = await w.FreshAsync(s.Id);
        Assert.Equal((501, (int?)null, (int?)null), (fb.ConvertedBookingId!.Value, fb.ConvertedLeaseId, fb.ConvertedServiceRequestId));
        Assert.Equal(((int?)null, 601, (int?)null), (fl.ConvertedBookingId, fl.ConvertedLeaseId!.Value, fl.ConvertedServiceRequestId));
        Assert.Equal(((int?)null, (int?)null, 701), (fs.ConvertedBookingId, fs.ConvertedLeaseId, fs.ConvertedServiceRequestId!.Value));
    }

    // ------------------------------------------------------------------------------------------ scope and state

    [Fact]
    public async Task A_lead_outside_the_scope_cannot_be_converted()
    {
        using var rig = await StartAsync();
        var w = rig.World;
        var owner = await AgentAsync(w, "owner");
        var intruder = await AgentAsync(w, "intruder");
        var lead = await OpenLeadAsync(rig, "V1", owner);
        var own = LeadScope.Own(intruder);

        Assert.Equal("leads.err.notFound", (await rig.Service.ConvertToBookingAsync(new LeadConvertToBooking(lead.Id, 1, BookingPaymentMode.Full), true, own, intruder)).ErrorKey);
        Assert.Equal("leads.err.notFound", (await rig.Service.ConvertToLeaseAsync(new LeadConvertToLease(lead.Id, 1, DateTime.UtcNow.Date, null, 1000m, 0m, 1), true, own, intruder)).ErrorKey);
        Assert.Equal("leads.err.notFound", (await rig.Service.ConvertToServiceRequestAsync(new LeadConvertToServiceRequest(lead.Id, 1), true, own, intruder)).ErrorKey);
        Assert.Equal("leads.err.notFound", (await rig.Service.ConvertToBookingAsync(new LeadConvertToBooking(lead.Id, 1, BookingPaymentMode.Full), true, LeadScope.None(intruder), intruder)).ErrorKey);

        Assert.Empty(rig.Calls);
        var after = await w.FreshAsync(lead.Id);
        Assert.Null(after.ConvertedBookingId);
        Assert.Equal(w.NewStageId, after.StageId);
        Assert.Equal(0, await w.Db.Users.CountAsync(u => u.Email == lead.Email));
    }

    [Fact]
    public async Task Closed_merged_and_anonymized_leads_cannot_be_converted()
    {
        using var rig = await StartAsync();
        var w = rig.World;
        var agent = await AgentAsync(w);
        var scope = LeadScope.Own(agent);
        var closed = await OpenLeadAsync(rig, "Z1", agent, l => { l.IsClosed = true; l.StageId = w.LostStageId; });
        var primary = await OpenLeadAsync(rig, "Z2", agent);
        var merged = await OpenLeadAsync(rig, "Z3", agent, l => l.MergedIntoLeadId = primary.Id);
        var anonymized = await OpenLeadAsync(rig, "Z4", agent, l => l.AnonymizedAt = DateTime.UtcNow);

        Assert.Equal("leads.err.closed", (await rig.Service.ConvertToBookingAsync(new LeadConvertToBooking(closed.Id, 1, BookingPaymentMode.Full), true, scope, agent)).ErrorKey);
        Assert.Equal("leads.err.notFound", (await rig.Service.ConvertToBookingAsync(new LeadConvertToBooking(merged.Id, 1, BookingPaymentMode.Full), true, scope, agent)).ErrorKey);
        Assert.Equal("leads.insights.err.anonymized", (await rig.Service.ConvertToBookingAsync(new LeadConvertToBooking(anonymized.Id, 1, BookingPaymentMode.Full), true, scope, agent)).ErrorKey);
        Assert.Empty(rig.Calls);
    }

    // ------------------------------------------------------------------------------------------ account resolution

    [Fact]
    public async Task Without_permission_to_create_an_account_a_lead_without_one_is_refused()
    {
        using var rig = await StartAsync();
        var agent = await AgentAsync(rig.World);
        var lead = await OpenLeadAsync(rig, "A1", agent);

        var result = await rig.Service.ConvertToBookingAsync(new LeadConvertToBooking(lead.Id, 1, BookingPaymentMode.Full), false, LeadScope.Own(agent), agent);
        Assert.Equal("leads.err.noAccount", result.ErrorKey);
        Assert.Empty(rig.Calls);
        Assert.Equal(0, await rig.World.Db.Users.CountAsync(u => u.Email == lead.Email));
    }

    [Fact]
    public async Task A_confirmed_account_with_the_lead_email_is_reused_not_duplicated()
    {
        using var rig = await StartAsync();
        var w = rig.World;
        var agent = await AgentAsync(w);
        var customer = await w.CustomerAsync("known.buyer@example.test", confirmed: true);
        var lead = await OpenLeadAsync(rig, "A2", agent, l => { l.Email = "Known.Buyer@Example.test"; l.NormalizedEmail = "known.buyer@example.test"; });
        var usersBefore = await w.Db.Users.CountAsync();

        var result = await rig.Service.ConvertToBookingAsync(new LeadConvertToBooking(lead.Id, 1, BookingPaymentMode.Full), false, LeadScope.Own(agent), agent);

        Assert.True(result.Success, result.ErrorKey);
        Assert.Equal(customer.Id, (await w.FreshAsync(lead.Id)).UserId);
        Assert.Equal(customer.Id, rig.Booking!.UserId);
        Assert.Equal(usersBefore, await w.Db.Users.CountAsync());
    }

    [Fact]
    public async Task An_unconfirmed_or_inactive_account_is_never_attached_to_staff_created_records()
    {
        using var rig = await StartAsync();
        var w = rig.World;
        var agent = await AgentAsync(w);
        await w.CustomerAsync("unconfirmed.buyer@example.test", confirmed: false);
        await w.CustomerAsync("inactive.buyer@example.test", confirmed: true, active: false);
        var unconfirmed = await OpenLeadAsync(rig, "A3", agent, l => { l.Email = "unconfirmed.buyer@example.test"; l.NormalizedEmail = l.Email; });
        var inactive = await OpenLeadAsync(rig, "A4", agent, l => { l.Email = "inactive.buyer@example.test"; l.NormalizedEmail = l.Email; });

        Assert.Equal("leads.insights.err.accountUnconfirmed",
            (await rig.Service.ConvertToBookingAsync(new LeadConvertToBooking(unconfirmed.Id, 1, BookingPaymentMode.Full), true, LeadScope.Own(agent), agent)).ErrorKey);
        Assert.Equal("leads.insights.err.accountInactive",
            (await rig.Service.ConvertToBookingAsync(new LeadConvertToBooking(inactive.Id, 1, BookingPaymentMode.Full), true, LeadScope.Own(agent), agent)).ErrorKey);
        Assert.Empty(rig.Calls);
    }

    [Fact]
    public async Task A_lead_without_an_email_cannot_get_an_account_created()
    {
        using var rig = await StartAsync();
        var agent = await AgentAsync(rig.World);
        var lead = await OpenLeadAsync(rig, "A5", agent, l => { l.Email = null; l.NormalizedEmail = null; });

        var result = await rig.Service.ConvertToBookingAsync(new LeadConvertToBooking(lead.Id, 1, BookingPaymentMode.Full), true, LeadScope.Own(agent), agent);
        Assert.Equal("leads.insights.err.needEmailForAccount", result.ErrorKey);
        Assert.Empty(rig.Calls);
    }

    [Fact]
    public async Task A_lead_already_linked_to_an_account_uses_that_account()
    {
        using var rig = await StartAsync();
        var w = rig.World;
        var agent = await AgentAsync(w);
        var customer = await w.CustomerAsync("linked.buyer@example.test", confirmed: true);
        var lead = await OpenLeadAsync(rig, "A6", agent, l => { l.UserId = customer.Id; l.Email = "different@example.test"; l.NormalizedEmail = l.Email; });

        var result = await rig.Service.ConvertToBookingAsync(new LeadConvertToBooking(lead.Id, 1, BookingPaymentMode.Full), false, LeadScope.Own(agent), agent);
        Assert.True(result.Success, result.ErrorKey);
        Assert.Equal(customer.Id, rig.Booking!.UserId);
    }

    // ------------------------------------------------------------------------------------------ link on registration

    [Fact]
    public async Task Registration_links_only_leads_that_match_the_verified_email_of_the_new_account()
    {
        using var rig = await StartAsync();
        var w = rig.World;
        var user = await w.CustomerAsync("new.customer@example.test", confirmed: true);
        var agent = await AgentAsync(w);

        var open = await OpenLeadAsync(rig, "R1", agent, l => { l.Email = "New.Customer@example.test"; l.NormalizedEmail = "new.customer@example.test"; });
        var closed = await OpenLeadAsync(rig, "R2", agent, l =>
        {
            l.Email = "new.customer@example.test"; l.NormalizedEmail = l.Email; l.IsClosed = true; l.StageId = w.LostStageId;
        });
        var other = await OpenLeadAsync(rig, "R3", agent);
        var alreadyLinked = await OpenLeadAsync(rig, "R4", agent, l => { l.Email = "new.customer@example.test"; l.NormalizedEmail = l.Email; l.UserId = "somebody-else"; });
        var anonymized = await OpenLeadAsync(rig, "R5", agent, l => { l.Email = "new.customer@example.test"; l.NormalizedEmail = l.Email; l.AnonymizedAt = DateTime.UtcNow; });
        var primary = await OpenLeadAsync(rig, "R6", agent);
        var merged = await OpenLeadAsync(rig, "R7", agent, l => { l.Email = "new.customer@example.test"; l.NormalizedEmail = l.Email; l.MergedIntoLeadId = primary.Id; });

        var linked = await rig.Service.LinkUserAccountAsync(user.Id, user.Email, null);

        // open + closed + the primary that a merged secondary with the verified email points to (same person as the duplicate matcher)
        Assert.Equal(3, linked);
        Assert.Equal(user.Id, (await w.FreshAsync(primary.Id)).UserId);
        Assert.Equal(user.Id, (await w.FreshAsync(open.Id)).UserId);
        Assert.Equal(user.Id, (await w.FreshAsync(closed.Id)).UserId);
        Assert.Null((await w.FreshAsync(other.Id)).UserId);
        Assert.Equal("somebody-else", (await w.FreshAsync(alreadyLinked.Id)).UserId);
        Assert.Null((await w.FreshAsync(anonymized.Id)).UserId);
        Assert.Null((await w.FreshAsync(merged.Id)).UserId);
        Assert.Equal(3, await w.Db.LeadActivities.CountAsync(a => a.Type == LeadActivityType.UserLinked));

        // idempotent
        Assert.Equal(0, await rig.Service.LinkUserAccountAsync(user.Id, user.Email, null));
    }

    [Fact]
    public async Task Registration_never_links_on_an_unverified_email_or_a_foreign_email_argument()
    {
        using var rig = await StartAsync();
        var w = rig.World;
        var agent = await AgentAsync(w);
        var unconfirmed = await w.CustomerAsync("unverified.customer@example.test", confirmed: false);
        var confirmed = await w.CustomerAsync("verified.customer@example.test", confirmed: true);
        var victim = await OpenLeadAsync(rig, "R8", agent, l => { l.Email = "victim@example.test"; l.NormalizedEmail = l.Email; });
        var mine = await OpenLeadAsync(rig, "R9", agent, l => { l.Email = "unverified.customer@example.test"; l.NormalizedEmail = l.Email; });

        Assert.Equal(0, await rig.Service.LinkUserAccountAsync(unconfirmed.Id, unconfirmed.Email, null));
        Assert.Null((await w.FreshAsync(mine.Id)).UserId);

        // the arguments can narrow but never widen: asking to link somebody else's email links nothing
        Assert.Equal(0, await rig.Service.LinkUserAccountAsync(confirmed.Id, "victim@example.test", null));
        Assert.Null((await w.FreshAsync(victim.Id)).UserId);

        Assert.Equal(0, await rig.Service.LinkUserAccountAsync("", "victim@example.test", null));
        Assert.Equal(0, await rig.Service.LinkUserAccountAsync("no-such-user", "victim@example.test", null));
    }
}
