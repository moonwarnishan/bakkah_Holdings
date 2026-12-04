using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Application.Services;
using BakkahHolding.Application.Settings;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Infrastructure.Data;
using BakkahHolding.Infrastructure.Services;
using BakkahHolding.Infrastructure.Services.BookingInstallments;
using BakkahHolding.Tests.Infrastructure;

namespace BakkahHolding.Tests;

/// <summary>Regression tests for the round-3 review fixes (security, permissions, payments, bookings).</summary>
public class ReviewRound3Tests
{
    // ------------------------------------------------------------------ raw HTML blog posts

    [Fact]
    public async Task Raw_html_posts_are_served_in_an_opaque_sandbox_without_the_site_nonce()
    {
        using var root = new BakkahWebFactory();
        await root.SeedAsync();
        var app = T4.Open(root, headerAuth: false);
        int id;
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var blog = new Blog
            {
                Title = "Raw", Slug = "raw-r3", IsPublished = true, IsRawHtml = true, PublishedAt = DateTime.UtcNow,
                Content = "<html><body><script>window.x=1</script></body></html>"
            };
            db.Blogs.Add(blog);
            await db.SaveChangesAsync();
            id = blog.Id;
        }
        using var client = T4.Client(app);

        var raw = await client.GetAsync($"/Blog/RawContent/{id}");
        var body = await raw.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, raw.StatusCode);
        var csp = string.Join(";", raw.Headers.GetValues("Content-Security-Policy"));
        Assert.Contains("sandbox", csp);
        Assert.DoesNotContain("allow-same-origin", csp);
        Assert.DoesNotContain("nonce=", body);

        var page = await (await client.GetAsync("/Blog/Details/raw-r3")).Content.ReadAsStringAsync();
        Assert.Contains("class=\"raw-frame\"", page);
        Assert.Contains("sandbox=\"allow-scripts", page);
        Assert.DoesNotContain("allow-same-origin", page);
    }

    [Fact]
    public async Task Raw_html_option_is_offered_only_to_holders_of_the_dedicated_permission()
    {
        using var root = new BakkahWebFactory();
        await root.SeedAsync();
        var app = T4.Open(root, headerAuth: true);
        string plain, trusted;
        using (var scope = app.Services.CreateScope())
        {
            plain = await UserWithRoleAsync(scope.ServiceProvider, "R3BlogEditor", Permissions.Blogs.Create, Permissions.Blogs.Edit);
            trusted = await UserWithRoleAsync(scope.ServiceProvider, "R3BlogTrusted", Permissions.Blogs.Create, Permissions.Blogs.RawHtml);
        }

        var withoutPerm = await T4.Client(app, plain).GetStringAsync("/Admin/Blogs/Create");
        var withPerm = await T4.Client(app, trusted).GetStringAsync("/Admin/Blogs/Create");

        Assert.DoesNotContain("name=\"IsRawHtml\"", withoutPerm);
        Assert.Contains("name=\"IsRawHtml\"", withPerm);
        Assert.False(Permissions.IsKnown("media.view") || Permissions.IsKnown("media.manage"));
        Assert.True(Permissions.IsKnown(Permissions.Blogs.RawHtml));
    }

    // ------------------------------------------------------------------ newsletter double opt-in

    [Fact]
    public async Task Newsletter_subscribe_needs_a_confirmation_token_and_never_reveals_or_reactivates()
    {
        using var root = new BakkahWebFactory();
        await root.SeedAsync();
        var app = root.WithWebHostBuilder(b => b.UseSetting("RateLimiting:Enabled", "false"));
        var fresh = "fresh-" + Guid.NewGuid().ToString("N")[..6] + "@example.test";
        var optedOut = "out-" + Guid.NewGuid().ToString("N")[..6] + "@example.test";
        using (var scope = app.Services.CreateScope())
        {
            var svc = scope.ServiceProvider.GetRequiredService<INewsletterSubscriberService>();
            await svc.ConfirmSubscriptionAsync(optedOut, "footer");
            await svc.UnsubscribeAsync(optedOut);
        }
        using var client = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var a = await (await client.PostAsJsonAsync("/api/newsletterapi/subscribe", new { email = fresh, source = new string('x', 500) })).Content.ReadAsStringAsync();
        var b = await (await client.PostAsJsonAsync("/api/newsletterapi/subscribe", new { email = optedOut })).Content.ReadAsStringAsync();
        Assert.Equal(a, b); // identical answer for new and previously opted-out addresses

        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            Assert.False(await db.NewsletterSubscribers.AnyAsync(s => s.Email == fresh));
            Assert.False(await db.NewsletterSubscribers.AnyAsync(s => s.Email == optedOut && s.IsActive));

            var tokens = scope.ServiceProvider.GetRequiredService<IUnsubscribeTokenService>();
            Assert.Null(tokens.ValidateConfirmation("garbage"));
            var token = tokens.CreateConfirmation(fresh, "x");
            Assert.Null(tokens.ValidateConfirmation(token + "A"));
            Assert.Null(tokens.Validate(token)); // a confirmation token is not an unsubscribe token
            var ok = await client.GetAsync("/api/newsletterapi/confirm?token=" + Uri.EscapeDataString(token));
            Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        }
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var sub = await db.NewsletterSubscribers.SingleAsync(s => s.Email == fresh);
            Assert.True(sub.IsActive);
            Assert.Equal("website", sub.Source); // unknown source falls back to the allow-list default
        }
    }

    // ------------------------------------------------------------------ role matrix / permissions

    [Fact]
    public async Task Manage_only_roles_for_careers_and_team_get_the_view_key_and_can_open_the_lists()
    {
        using var root = new BakkahWebFactory();
        await root.SeedAsync();
        var app = T4.Open(root, headerAuth: true);
        string careers, team;
        using (var scope = app.Services.CreateScope())
        {
            careers = await UserWithRoleAsync(scope.ServiceProvider, "R3CareersManage", Permissions.Careers.Manage, Permissions.Dashboard.View);
            team = await UserWithRoleAsync(scope.ServiceProvider, "R3TeamManage", Permissions.Team.Manage, Permissions.Dashboard.View);
            var roles = scope.ServiceProvider.GetRequiredService<IRolePermissionService>();
            Assert.Contains(Permissions.Careers.View, await roles.GetRolePermissionsAsync("R3CareersManage"));
            Assert.Contains(Permissions.Team.View, await roles.GetRolePermissionsAsync("R3TeamManage"));
        }

        Assert.Equal(HttpStatusCode.OK, (await T4.Client(app, careers).GetAsync("/Admin/Careers/Create")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await T4.Client(app, team).GetAsync("/Admin/TeamMembers")).StatusCode);
    }

    [Fact]
    public async Task View_only_role_does_not_see_write_controls_in_list_pages()
    {
        using var root = new BakkahWebFactory();
        await root.SeedAsync();
        var app = T4.Open(root, headerAuth: true);
        string viewer;
        using (var scope = app.Services.CreateScope())
        {
            viewer = await UserWithRoleAsync(scope.ServiceProvider, "R3PropViewer", Permissions.Properties.View, Permissions.Dashboard.View);
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.Properties.Add(new Property { Title = "R3 View", Slug = "r3-view", Price = 10m, IsActive = true, IsVerified = true });
            await db.SaveChangesAsync();
        }

        var html = await T4.Client(app, viewer).GetStringAsync("/Admin/Properties");
        Assert.DoesNotContain("asp-permission", html);
        Assert.DoesNotContain("/Admin/Properties/Create", html);
        Assert.DoesNotContain("/Admin/Properties/Delete", html);
        Assert.DoesNotContain("/Admin/Properties/ToggleActive", html);
    }

    [Fact]
    public async Task Status_toggle_actions_exist_for_every_toggle_form()
    {
        using var root = new BakkahWebFactory();
        await root.SeedAsync();
        var actions = root.Services.GetRequiredService<Microsoft.AspNetCore.Mvc.Infrastructure.IActionDescriptorCollectionProvider>()
            .ActionDescriptors.Items.OfType<Microsoft.AspNetCore.Mvc.Controllers.ControllerActionDescriptor>()
            .Select(d => d.ControllerName + "/" + d.ActionName).ToHashSet();
        foreach (var a in new[] { "BlogTags/ToggleStatus", "FAQs/ToggleStatus", "FAQs/ToggleCategoryStatus",
                     "Locations/ToggleCountryStatus", "Locations/ToggleStateStatus", "Locations/ToggleCityStatus" })
            Assert.Contains(a, actions);
    }

    // ------------------------------------------------------------------ service providers

    [Fact]
    public async Task Deactivated_users_and_the_requesting_customer_cannot_be_assigned_as_provider()
    {
        using var env = await T3Env.CreateAsync();
        var requests = env.Sp.GetRequiredService<IServiceRequestService>();
        var catalog = env.Sp.GetRequiredService<IServiceCatalogService>();
        var customer = await env.NewUserAsync("cust", RoleNames.ServiceProvider); // also holds the provider role
        var active = await env.NewUserAsync("prov", RoleNames.ServiceProvider);
        var inactive = await env.NewUserAsync("gone", RoleNames.ServiceProvider);
        var users = env.Sp.GetRequiredService<UserManager<ApplicationUser>>();
        var u = (await users.FindByIdAsync(inactive))!;
        u.IsActive = false;
        await users.UpdateAsync(u);

        var cat = await catalog.SaveCategoryAsync(new ServiceCategory { NameEn = "R3 cat" });
        var item = await catalog.SaveItemAsync(new ServiceItem { ServiceCategoryId = cat.Id, NameEn = "R3 item" });
        var submit = await requests.SubmitAsync(new SubmitServiceRequest(item.Id, customer, "Cust", "01700000000", null, "House 1, Road 2", null, DateTime.Today.AddDays(2), null));
        Assert.True(submit.Success);
        var id = submit.Request!.Id;

        var options = await requests.GetProviderOptionsAsync();
        Assert.Contains(options, o => o.UserId == active);
        Assert.DoesNotContain(options, o => o.UserId == inactive);
        Assert.False((await requests.AssignAsync(id, inactive, "admin")).Success);
        Assert.False((await requests.AssignAsync(id, customer, "admin")).Success);
        Assert.True((await requests.AssignAsync(id, active, "admin")).Success);
    }

    // ------------------------------------------------------------------ rent listings and property deletion

    [Fact]
    public async Task Rent_listings_cannot_be_booked_or_financed_even_by_a_direct_request()
    {
        using var env = await T3Env.CreateAsync(depositPercent: "10", tenures: "3");
        var buyer = await env.NewUserAsync("buyer");
        var cat = new PropertyCategory { Name = "For Rent", Slug = "for-rent-r3" };
        env.Db.PropertyCategories.Add(cat);
        await env.Db.SaveChangesAsync();
        var property = await env.NewPropertyAsync(500_000m);
        property.PropertyCategoryId = cat.Id;
        await env.Db.SaveChangesAsync();

        var quote = await env.Sp.GetRequiredService<BookingQuoteService>().GetQuoteAsync(property.Id);
        Assert.NotNull(quote);
        Assert.False(quote!.Bookable);
        Assert.Equal("booking.reason.rentListing", quote.UnavailableReasonKey);

        var bookings = env.Sp.GetRequiredService<IBookingService>();
        Assert.False((await bookings.CreateAsync(T3Env.BookingRequest(property.Id, buyer, BookingPaymentMode.Full))).Success);
        Assert.False((await bookings.CreateAsync(T3Env.BookingRequest(property.Id, buyer, BookingPaymentMode.Installment, 3, 100_000m))).Success);
        Assert.Equal(PropertyStatus.Available, await env.StatusOfAsync(property.Id));
    }

    [Fact]
    public async Task Property_with_a_live_booking_cannot_be_deleted_and_its_booking_stays_visible()
    {
        using var env = await T3Env.CreateAsync(depositPercent: "10", tenures: "3");
        var buyer = await env.NewUserAsync("buyer");
        var property = await env.NewPropertyAsync(800_000m);
        var created = await env.Sp.GetRequiredService<IBookingService>().CreateAsync(T3Env.BookingRequest(property.Id, buyer, BookingPaymentMode.Deposit));
        Assert.True(created.Success, created.Error);

        var guard = env.Sp.GetRequiredService<IPropertyStatusGuard>();
        Assert.True(await guard.HasFinancialRecordsAsync(property.Id));
        await Assert.ThrowsAsync<BakkahHolding.Application.Common.PropertyLockedException>(
            () => env.Sp.GetRequiredService<IPropertyService>().SoftDeletePropertyAsync(property.Id, "admin"));

        // a property that was already soft-deleted must not hide the booking either
        env.Db.ChangeTracker.Clear();
        var p = await env.Db.Properties.SingleAsync(x => x.Id == property.Id);
        p.IsDeleted = true;
        await env.Db.SaveChangesAsync();
        var booking = await env.Sp.GetRequiredService<IBookingService>().GetAsync(created.Booking!.Id);
        Assert.NotNull(booking);
        Assert.NotNull(booking!.Property);
    }

    // ------------------------------------------------------------------ payments: reconciliation

    private sealed class Env3
    {
        public required WebApplicationFactory<Program> Factory { get; init; }
        public required T2Gateway Gateway { get; init; }
        public required List<PaymentSettlement> Settled { get; init; }
        public required FlakyHandler Handler { get; init; }
    }

    private sealed class FlakyHandler : IPaymentSettlementHandler
    {
        public bool Fail { get; set; }
        public List<PaymentSettlement> Log { get; } = new();
        public PaymentPurposeType Purpose => PaymentPurposeType.Service;
        public Task HandleAsync(PaymentSettlement settlement, CancellationToken ct = default)
        {
            if (Fail) throw new InvalidOperationException("handler down");
            Log.Add(settlement);
            return Task.CompletedTask;
        }
    }

    private static async Task<Env3> PaymentsEnvAsync(BakkahWebFactory root)
    {
        await root.SeedAsync();
        var gateway = new T2Gateway();
        var handler = new FlakyHandler();
        var factory = root.WithWebHostBuilder(b => b.ConfigureServices(s =>
        {
            s.RemoveAll<ISslCommerzGateway>();
            s.AddSingleton<ISslCommerzGateway>(gateway);
            s.RemoveAll<IPaymentSettlementHandler>();
            s.AddSingleton<IPaymentSettlementHandler>(handler);
        }));
        using (var scope = factory.Services.CreateScope())
        {
            var settings = scope.ServiceProvider.GetRequiredService<ISiteSettings>();
            await settings.SaveAsync(new Dictionary<string, string?>
            {
                [SettingKeys.Payment.GatewayEnabled] = "true",
                [SettingKeys.Payment.StoreId] = "r3store",
                [SettingKeys.Payment.MaxGatewayAmount] = "500000",
                [SettingKeys.Payment.MinGatewayAmount] = "10",
            });
            await settings.SetSslCommerzStorePasswordAsync("R3-store-password");
        }
        return new Env3 { Factory = factory, Gateway = gateway, Settled = handler.Log, Handler = handler };
    }

    private static CreatePaymentRequest Req(decimal amount = 2500m) =>
        new(PaymentPurposeType.Service, 5, amount, "BDT", "user-r3", "R3 User", "r3@example.test", "01700000000", "Plumbing");

    [Fact]
    public async Task Admin_rejected_review_payments_are_not_resurrected_by_reconciliation()
    {
        using var root = new BakkahWebFactory();
        var env = await PaymentsEnvAsync(root);
        using var scope = env.Factory.Services.CreateScope();
        var payments = scope.ServiceProvider.GetRequiredService<IPaymentService>();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var s = await payments.CreateSessionAsync(Req(2500m));
        // gateway says VALID but with a different amount => Review
        env.Gateway.Validations["VR"] = T2Gateway.Valid(s.TranId, "VR", 2400m);
        await payments.ConfirmPaymentAsync(s.TranId, new GatewayCallback("ipn", s.TranId, "VR", "VALID", null, null, null, "{}"));
        Assert.Equal(PaymentStatus.Review, (await db.Payments.AsNoTracking().SingleAsync()).Status);
        await scope.ServiceProvider.GetRequiredService<IPaymentAdminService>().RejectReviewAsync(s.PaymentId, "admin-1", "not ours");

        var p = await db.Payments.SingleAsync();
        p.LastCheckedAt = DateTime.UtcNow.AddHours(-2);
        await db.SaveChangesAsync();
        env.Gateway.Queries[s.TranId] = new GatewayQueryResult(true, true, "VALID", s.TranId, "VR", "B1", null, "{}");

        await payments.ReconcilePendingAsync();
        await payments.QueryAsync(s.TranId);
        await payments.ConfirmPaymentAsync(s.TranId, new GatewayCallback("ipn", s.TranId, "VR", "VALID", null, null, null, "{}"));

        db.ChangeTracker.Clear();
        Assert.Equal(PaymentStatus.Failed, (await db.Payments.AsNoTracking().SingleAsync()).Status);
        Assert.Single(await db.PaymentLedgerEntries.AsNoTracking().Where(l => l.EntryType == LedgerEntryType.ReviewFlagged).ToListAsync());
    }

    [Fact]
    public async Task Expired_payments_are_rechecked_and_settle_when_the_gateway_reports_them_valid()
    {
        using var root = new BakkahWebFactory();
        var env = await PaymentsEnvAsync(root);
        using var scope = env.Factory.Services.CreateScope();
        var payments = scope.ServiceProvider.GetRequiredService<IPaymentService>();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var s = await payments.CreateSessionAsync(Req(2500m));
        await payments.MarkNotCompletedAsync(s.TranId, PaymentStatus.Expired, "Session expired without payment");
        var p = await db.Payments.SingleAsync();
        p.LastCheckedAt = DateTime.UtcNow.AddHours(-1);
        await db.SaveChangesAsync();
        env.Gateway.Queries[s.TranId] = new GatewayQueryResult(true, true, "VALID", s.TranId, "VX", "BX", null, "{}");
        env.Gateway.Validations["VX"] = T2Gateway.Valid(s.TranId, "VX", 2500m, bankTran: "BX");

        var changed = await payments.ReconcilePendingAsync();

        Assert.Equal(1, changed);
        db.ChangeTracker.Clear();
        Assert.Equal(PaymentStatus.Paid, (await db.Payments.AsNoTracking().SingleAsync()).Status);
        Assert.Single(env.Settled);
    }

    [Fact]
    public async Task Stale_pending_payment_valid_at_the_gateway_but_unsettleable_goes_to_review_not_expired()
    {
        using var root = new BakkahWebFactory();
        var env = await PaymentsEnvAsync(root);
        using var scope = env.Factory.Services.CreateScope();
        var payments = scope.ServiceProvider.GetRequiredService<IPaymentService>();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var s = await payments.CreateSessionAsync(Req(2500m));
        var p = await db.Payments.SingleAsync();
        p.CreatedAt = DateTime.UtcNow.AddDays(-9);
        await db.SaveChangesAsync();
        env.Handler.Fail = true;
        env.Gateway.Queries[s.TranId] = new GatewayQueryResult(true, true, "VALID", s.TranId, "VS", "BS", null, "{}");
        env.Gateway.Validations["VS"] = T2Gateway.Valid(s.TranId, "VS", 2500m, bankTran: "BS");

        await payments.ReconcilePendingAsync();

        db.ChangeTracker.Clear();
        var after = await db.Payments.AsNoTracking().SingleAsync();
        Assert.Equal(PaymentStatus.Review, after.Status);
        Assert.Contains(await db.PaymentLedgerEntries.AsNoTracking().ToListAsync(), e => e.EntryType == LedgerEntryType.ReviewFlagged);

        // an unpaid stale session is still expired, but only after the gateway was asked
        var s2 = await payments.CreateSessionAsync(Req(900m));
        var p2 = await db.Payments.SingleAsync(x => x.TranId == s2.TranId);
        p2.CreatedAt = DateTime.UtcNow.AddDays(-9);
        await db.SaveChangesAsync();
        await payments.ReconcilePendingAsync();
        db.ChangeTracker.Clear();
        Assert.Equal(PaymentStatus.Expired, (await db.Payments.AsNoTracking().SingleAsync(x => x.TranId == s2.TranId)).Status);
    }

    // ------------------------------------------------------------------ business-day reporting

    [Fact]
    public async Task Reports_bucket_and_filter_by_the_bangladesh_business_day()
    {
        using var root = new BakkahWebFactory();
        await root.SeedAsync();
        using var scope = root.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        // 20:00 UTC on 1 March is 02:00 on 2 March in Dhaka.
        var paidAt = new DateTime(2026, 3, 1, 20, 0, 0, DateTimeKind.Utc);
        db.Payments.Add(new Payment
        {
            TranId = "R3-REP-1", PurposeType = PaymentPurposeType.Service, PurposeRefId = 1, UserId = "u", Amount = 1000m, Currency = "BDT",
            Status = PaymentStatus.Paid, PaidAt = paidAt
        });
        await db.SaveChangesAsync();
        var stored = await db.Payments.SingleAsync(x => x.TranId == "R3-REP-1");
        stored.CreatedAt = paidAt; // the context stamps CreatedAt on insert
        await db.SaveChangesAsync();

        var reporting = scope.ServiceProvider.GetRequiredService<IReportingService>();
        var points = await reporting.GetDailyRevenueAsync(new DateTime(2026, 3, 1), new DateTime(2026, 3, 3));
        Assert.Equal(0m, points.Single(x => x.Day == new DateTime(2026, 3, 1)).Amount);
        Assert.Equal(1000m, points.Single(x => x.Day == new DateTime(2026, 3, 2)).Amount);

        var mar2 = await reporting.GetPaymentSummaryAsync(new DateTime(2026, 3, 2), new DateTime(2026, 3, 2));
        var mar1 = await reporting.GetPaymentSummaryAsync(new DateTime(2026, 3, 1), new DateTime(2026, 3, 1));
        Assert.Equal(1000m, mar2.TotalPaid);
        Assert.Equal(0m, mar1.TotalPaid);

        Assert.Equal(new DateTime(2026, 3, 1, 18, 0, 0, DateTimeKind.Utc), BusinessTime.StartOfDayUtc(new DateTime(2026, 3, 2)));
    }

    // ------------------------------------------------------------------ manifest

    [Fact]
    public async Task Web_manifest_is_generated_from_site_settings()
    {
        using var root = new BakkahWebFactory();
        await root.SeedAsync();
        var app = T4.Open(root, headerAuth: false);
        using (var scope = app.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<ISiteSettings>().SaveAsync(new Dictionary<string, string?>
            {
                [SettingKeys.Branding.SiteNameEn] = "Manifest Brand"
            });
        }
        using var client = T4.Client(app);

        var res = await client.GetAsync("/site.webmanifest");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        Assert.Equal("Manifest Brand", doc.RootElement.GetProperty("name").GetString());
        Assert.Equal("en", doc.RootElement.GetProperty("lang").GetString());
        Assert.True(doc.RootElement.GetProperty("theme_color").GetString()!.StartsWith('#'));
    }

    // ------------------------------------------------------------------ helpers

    private static async Task<string> UserWithRoleAsync(IServiceProvider sp, string roleName, params string[] keys)
    {
        var um0 = sp.GetRequiredService<UserManager<ApplicationUser>>();
        var admin = (await um0.FindByEmailAsync("admin@bakkahholdings.com"))!;
        var actor = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity(
            new[] { new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.NameIdentifier, admin.Id) }, "test"));
        // the role administration service also grants the matching .view key, like the roles screen does
        var created = await sp.GetRequiredService<IRoleAdministrationService>().CreateRoleAsync(actor, roleName, keys);
        Assert.True(created.Success, created.Error);
        var um = sp.GetRequiredService<UserManager<ApplicationUser>>();
        var email = roleName.ToLowerInvariant() + "@example.test";
        var user = new ApplicationUser { UserName = email, Email = email, FirstName = "R", LastName = "Three", EmailConfirmed = true, IsActive = true };
        Assert.True((await um.CreateAsync(user, "Test-Pass-123!")).Succeeded);
        Assert.True((await um.AddToRoleAsync(user, roleName)).Succeeded);
        return user.Id;
    }
}
