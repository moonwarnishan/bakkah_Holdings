using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using BakkahHolding.Application.Common;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Application.Navigation;
using BakkahHolding.Application.Settings;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Infrastructure.Data;
using BakkahHolding.Infrastructure.Services;
using BakkahHolding.Infrastructure.Services.BookingInstallments;
using BakkahHolding.Tests.Infrastructure;

namespace BakkahHolding.Tests;

/// <summary>Review fixer round 1: security, payment, booking and consistency regressions.</summary>
public class ReviewRound1Tests
{
    // ------------------------------------------------------------------ payments

    private static (WebApplicationFactory<Program> Factory, FakeGateway Gateway) OpenWithGateway(BakkahWebFactory root)
    {
        var gateway = new FakeGateway();
        var factory = root.WithWebHostBuilder(b =>
        {
            b.UseSetting("RateLimiting:Enabled", "false");
            b.ConfigureServices(s =>
            {
                s.RemoveAll<ISslCommerzGateway>();
                s.AddSingleton<ISslCommerzGateway>(gateway);
            });
        });
        return (factory, gateway);
    }

    private static async Task ConfigureGatewayAsync(IServiceProvider sp)
    {
        var settings = sp.GetRequiredService<ISiteSettings>();
        await settings.SaveAsync(new Dictionary<string, string?>
        {
            [SettingKeys.Payment.GatewayEnabled] = "true",
            [SettingKeys.Payment.StoreId] = "teststore",
            [SettingKeys.Payment.MaxGatewayAmount] = "500000",
            [SettingKeys.Payment.MinGatewayAmount] = "10",
        });
        await settings.SetSslCommerzStorePasswordAsync("test-store-password");
    }

    private static CreatePaymentRequest Req(decimal amount = 1500m, string? email = "user@example.com", int refId = 42) =>
        new(PaymentPurposeType.Service, refId, amount, "BDT", "user-1", "Test User", email, "01700000000", "AC servicing");

    [Fact]
    public async Task Fail_and_cancel_callbacks_are_hints_that_need_the_gateway_to_agree_and_a_late_payment_still_wins()
    {
        using var root = new BakkahWebFactory();
        await root.SeedAsync();
        var (factory, gateway) = OpenWithGateway(root);
        using (var scope = factory.Services.CreateScope()) await ConfigureGatewayAsync(scope.ServiceProvider);

        string tranId; int paymentId;
        using (var scope = factory.Services.CreateScope())
        {
            var s = await scope.ServiceProvider.GetRequiredService<IPaymentService>().CreateSessionAsync(Req());
            tranId = s.TranId; paymentId = s.PaymentId;
        }
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        async Task<PaymentStatus> StatusAsync()
        {
            using var scope = factory.Services.CreateScope();
            return (await scope.ServiceProvider.GetRequiredService<IPaymentService>().GetAsync(paymentId))!.Status;
        }

        // A forged cancel/fail request changes nothing while the gateway does not report the failure.
        await client.PostAsync("/payments/sslcommerz/cancel", new FormUrlEncodedContent(new Dictionary<string, string> { ["tran_id"] = tranId }));
        await client.PostAsync("/payments/sslcommerz/fail", new FormUrlEncodedContent(new Dictionary<string, string> { ["tran_id"] = tranId }));
        await client.PostAsync("/payments/sslcommerz/ipn", new FormUrlEncodedContent(new Dictionary<string, string> { ["tran_id"] = tranId, ["status"] = "FAILED" }));
        Assert.Equal(PaymentStatus.Pending, await StatusAsync());

        // When the gateway itself says CANCELLED the callback is honoured.
        gateway.Queries[tranId] = new GatewayQueryResult(true, true, "CANCELLED", tranId, null, null, null, "{}");
        await client.PostAsync("/payments/sslcommerz/cancel", new FormUrlEncodedContent(new Dictionary<string, string> { ["tran_id"] = tranId }));
        Assert.Equal(PaymentStatus.Cancelled, await StatusAsync());

        // The customer then really paid (same session): reconciliation re-checks closed payments and settles it.
        gateway.Queries[tranId] = new GatewayQueryResult(true, true, "VALID", tranId, "VAL-LATE", "BANK-LATE", null, "{}");
        gateway.Validations["VAL-LATE"] = FakeGateway.Valid(tranId, "VAL-LATE", 1500m, bankTran: "BANK-LATE");
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var row = await db.Payments.SingleAsync(p => p.Id == paymentId);
            row.LastCheckedAt = DateTime.UtcNow.AddHours(-2);
            await db.SaveChangesAsync();
            await scope.ServiceProvider.GetRequiredService<IPaymentService>().ReconcilePendingAsync();
        }
        Assert.Equal(PaymentStatus.Paid, await StatusAsync());
    }

    [Fact]
    public async Task Transaction_ids_are_unguessable_and_fit_the_gateway_limit()
    {
        using var root = new BakkahWebFactory();
        await root.SeedAsync();
        var (factory, _) = OpenWithGateway(root);
        using var scope = factory.Services.CreateScope();
        await ConfigureGatewayAsync(scope.ServiceProvider);
        var payments = scope.ServiceProvider.GetRequiredService<IPaymentService>();

        var ids = new List<string>();
        for (var i = 0; i < 5; i++) ids.Add((await payments.CreateSessionAsync(Req(1500m + i, refId: 100 + i))).TranId);

        Assert.All(ids, id => Assert.InRange(id.Length, 20, 30));
        Assert.Equal(ids.Count, ids.Distinct().Count());
        // 80 random bits after "BK" + purpose letter + yyMMdd
        Assert.All(ids, id => Assert.Matches("^BK[A-Z][0-9]{6}[0-9A-F]{20}$", id));
    }

    [Fact]
    public async Task A_double_click_reuses_the_open_session_instead_of_creating_a_second_full_amount_session()
    {
        using var root = new BakkahWebFactory();
        await root.SeedAsync();
        var (factory, gateway) = OpenWithGateway(root);
        using var scope = factory.Services.CreateScope();
        await ConfigureGatewayAsync(scope.ServiceProvider);
        var payments = scope.ServiceProvider.GetRequiredService<IPaymentService>();

        var first = await payments.CreateSessionAsync(Req(2000m));
        var second = await payments.CreateSessionAsync(Req(2000m));
        Assert.True(first.Success && second.Success);
        Assert.Equal(first.TranId, second.TranId);
        Assert.Single(gateway.InitRequests);

        // A different amount is a different request and gets its own session.
        var other = await payments.CreateSessionAsync(Req(2100m));
        Assert.NotEqual(first.TranId, other.TranId);
    }

    [Fact]
    public async Task A_long_customer_email_is_replaced_never_truncated_and_no_city_is_invented()
    {
        using var root = new BakkahWebFactory();
        await root.SeedAsync();
        var (factory, gateway) = OpenWithGateway(root);
        using var scope = factory.Services.CreateScope();
        await ConfigureGatewayAsync(scope.ServiceProvider);
        var payments = scope.ServiceProvider.GetRequiredService<IPaymentService>();

        var longEmail = new string('a', 60) + "@example.com";
        await payments.CreateSessionAsync(Req(1500m, longEmail));
        var sent = gateway.InitRequests.Single();
        Assert.True(sent.CustomerEmail.Length <= 50);
        Assert.NotEqual(longEmail[..50], sent.CustomerEmail);
        Assert.Contains("@", sent.CustomerEmail);

        // The default city/postcode come from the Contact settings, not from literals in the service.
        var site = scope.ServiceProvider.GetRequiredService<ISiteSettings>();
        await site.SaveAsync(new Dictionary<string, string?> { [SettingKeys.Contact.City] = "Chattogram", [SettingKeys.Contact.Postcode] = "4000" });
        await payments.CreateSessionAsync(Req(1600m, refId: 77));
        var second = gateway.InitRequests.Last();
        Assert.Equal("Chattogram", second.CustomerCity);
        Assert.Equal("4000", second.CustomerPostcode);
    }

    // ------------------------------------------------------------------ booking and installments

    [Fact]
    public async Task A_pending_bank_transfer_keeps_the_booking_and_the_property_held_however_old_it_is()
    {
        using var env = await T3Env.CreateAsync();
        var buyer = await env.NewUserAsync("buyer");
        var property = await env.NewPropertyAsync();
        var bookings = env.Sp.GetRequiredService<IBookingService>();

        var created = await bookings.CreateAsync(T3Env.BookingRequest(property.Id, buyer, BookingPaymentMode.Full));
        var entity = await env.Db.Bookings.SingleAsync(b => b.Id == created.Booking!.Id);
        entity.ReservedUntil = DateTime.UtcNow.AddDays(-2);
        env.Db.Payments.Add(new Payment
        {
            TranId = "BT-OLD-" + Guid.NewGuid().ToString("N")[..8], PurposeType = PaymentPurposeType.Full, PurposeRefId = entity.Id,
            UserId = buyer, Amount = 1_000_000m, Currency = "BDT", Status = PaymentStatus.Pending, Method = PaymentMethod.BankTransfer,
            CreatedAt = DateTime.UtcNow.AddDays(-3)
        });
        await env.Db.SaveChangesAsync();

        Assert.Equal(0, await bookings.ExpireStaleAsync());
        Assert.Equal(BookingStatus.Pending, (await bookings.GetAsync(entity.Id))!.Status);
        Assert.Equal(PropertyStatus.Reserved, await env.StatusOfAsync(property.Id));
    }

    [Fact]
    public async Task Bank_transfer_purposes_must_match_the_booking_mode_and_a_live_hold()
    {
        using var env = await T3Env.CreateAsync(depositPercent: "10", tenures: "3");
        var buyer = await env.NewUserAsync("buyer");
        var other = await env.NewUserAsync("other");
        var bookings = env.Sp.GetRequiredService<IBookingService>();
        var resolver = env.Sp.GetRequiredService<IPaymentPurposeResolver>();
        var installments = env.Sp.GetRequiredService<IInstallmentService>();

        var instProperty = await env.NewPropertyAsync();
        var inst = await bookings.CreateAsync(T3Env.BookingRequest(instProperty.Id, buyer, BookingPaymentMode.Installment, 3, 100_000m));
        Assert.True(inst.Success, inst.Error);
        var lines = (await installments.GetPlanForBookingAsync(inst.Booking!.Id))!.Installments.OrderBy(i => i.Number).ToList();

        // Deposit/Full money would never be applied to an installment booking.
        Assert.False((await resolver.ResolveForUserAsync(PaymentPurposeType.Deposit, inst.Booking.Id, buyer)).Found);
        Assert.False((await resolver.ResolveForUserAsync(PaymentPurposeType.Full, inst.Booking.Id, buyer)).Found);
        // The down payment is payable, later lines are locked until it is paid, and nobody else can pay it.
        Assert.True((await resolver.ResolveForUserAsync(PaymentPurposeType.Installment, lines[0].Id, buyer)).Found);
        Assert.False((await resolver.ResolveForUserAsync(PaymentPurposeType.Installment, lines[1].Id, buyer)).Found);
        Assert.False((await resolver.ResolveForUserAsync(PaymentPurposeType.Installment, lines[0].Id, other)).Found);

        // A lapsed (not yet swept) hold cannot take new transfers.
        var fullProperty = await env.NewPropertyAsync();
        var full = await bookings.CreateAsync(T3Env.BookingRequest(fullProperty.Id, other, BookingPaymentMode.Full));
        Assert.True((await resolver.ResolveForUserAsync(PaymentPurposeType.Full, full.Booking!.Id, other)).Found);
        var entity = await env.Db.Bookings.SingleAsync(b => b.Id == full.Booking.Id);
        entity.ReservedUntil = DateTime.UtcNow.AddMinutes(-1);
        await env.Db.SaveChangesAsync();
        Assert.False((await resolver.ResolveForUserAsync(PaymentPurposeType.Full, full.Booking.Id, other)).Found);
    }

    [Fact]
    public async Task Late_fees_do_not_count_toward_the_booking_so_it_is_not_Paid_while_a_line_is_still_open()
    {
        using var env = await T3Env.CreateAsync(depositPercent: "10", tenures: "3");
        var buyer = await env.NewUserAsync("buyer");
        var property = await env.NewPropertyAsync();
        var bookings = env.Sp.GetRequiredService<IBookingService>();
        var installments = env.Sp.GetRequiredService<IInstallmentService>();

        var created = await bookings.CreateAsync(T3Env.BookingRequest(property.Id, buyer, BookingPaymentMode.Installment, 3, 100_000m));
        var bookingId = created.Booking!.Id;
        var lines = (await installments.GetPlanForBookingAsync(bookingId))!.Installments.OrderBy(i => i.Number).ToList();

        var fined = await env.Db.Installments.SingleAsync(i => i.Id == lines[1].Id);
        fined.LateFee = 500m;
        await env.Db.SaveChangesAsync();

        await env.SettleAsync(PaymentPurposeType.Installment, lines[0].Id, lines[0].Amount, buyer);
        await env.SettleAsync(PaymentPurposeType.Installment, lines[1].Id, lines[1].Amount + 500m, buyer);   // paid late, fee included
        await env.SettleAsync(PaymentPurposeType.Installment, lines[2].Id, lines[2].Amount, buyer);
        await env.SettleAsync(PaymentPurposeType.Installment, lines[3].Id, lines[3].Amount - 500m, buyer);   // 500 short on the last line

        env.Db.ChangeTracker.Clear();
        var booking = (await bookings.GetAsync(bookingId))!;
        Assert.NotEqual(BookingStatus.Paid, booking.Status);
        Assert.Equal(BookingStatus.PartiallyPaid, booking.Status);
        Assert.NotEqual(PropertyStatus.Sold, await env.StatusOfAsync(property.Id));

        // Paying the remaining 500 completes it.
        await env.SettleAsync(PaymentPurposeType.Installment, lines[3].Id, 500m, buyer);
        env.Db.ChangeTracker.Clear();
        Assert.Equal(BookingStatus.Paid, (await bookings.GetAsync(bookingId))!.Status);
    }

    [Fact]
    public async Task Paying_more_than_is_due_is_flagged_in_the_ledger_once()
    {
        using var env = await T3Env.CreateAsync(depositPercent: "10", tenures: "3");
        var buyer = await env.NewUserAsync("buyer");
        var property = await env.NewPropertyAsync();
        var bookings = env.Sp.GetRequiredService<IBookingService>();
        var installments = env.Sp.GetRequiredService<IInstallmentService>();

        var created = await bookings.CreateAsync(T3Env.BookingRequest(property.Id, buyer, BookingPaymentMode.Installment, 3, 100_000m));
        var lines = (await installments.GetPlanForBookingAsync(created.Booking!.Id))!.Installments.OrderBy(i => i.Number).ToList();

        var payment = await env.SettleAsync(PaymentPurposeType.Installment, lines[0].Id, 130_000m, buyer);
        await env.NotifyAsync(payment, PaymentStatus.Paid);   // handlers are idempotent: still one flag

        var flags = await env.Db.PaymentLedgerEntries.Where(e => e.PaymentId == payment.Id && e.EntryType == LedgerEntryType.Adjustment).ToListAsync();
        var flag = Assert.Single(flags);
        Assert.StartsWith("[OVERPAYMENT]", flag.Note);
        Assert.Equal(30_000m, flag.Amount);
    }

    [Fact]
    public async Task Editing_a_property_by_hand_never_overwrites_a_booking_driven_status()
    {
        using var env = await T3Env.CreateAsync();
        var buyer = await env.NewUserAsync("buyer");
        var property = await env.NewPropertyAsync();
        var bookings = env.Sp.GetRequiredService<IBookingService>();
        var properties = env.Sp.GetRequiredService<IPropertyService>();

        var created = await bookings.CreateAsync(T3Env.BookingRequest(property.Id, buyer, BookingPaymentMode.Full));
        Assert.True(created.Success, created.Error);
        Assert.Equal(PropertyStatus.Reserved, await env.StatusOfAsync(property.Id));

        // The admin form could not show "Reserved", so a plain save posts Available.
        env.Db.ChangeTracker.Clear();
        var posted = await env.Db.Properties.AsNoTracking().SingleAsync(p => p.Id == property.Id);
        posted.Status = PropertyStatus.Available;
        Assert.True(await properties.UpdateAdminPropertyAsync(property.Id, posted, null));
        Assert.Equal(PropertyStatus.Reserved, await env.StatusOfAsync(property.Id));

        // Posting Sold over a held property is ignored too.
        posted.Status = PropertyStatus.Sold;
        await properties.UpdateAdminPropertyAsync(property.Id, posted, null);
        Assert.Equal(PropertyStatus.Reserved, await env.StatusOfAsync(property.Id));
    }

    // ------------------------------------------------------------------ business time

    [Fact]
    public void Business_dates_follow_Dhaka_time_not_UTC()
    {
        // 20:00 UTC on 4 Feb is 02:00 on 5 Feb in Dhaka (UTC+6).
        Assert.Equal(new DateTime(2026, 2, 5), BusinessTime.LocalDate(new DateTime(2026, 2, 4, 20, 0, 0, DateTimeKind.Utc)));
        Assert.Equal(new DateTime(2026, 2, 4), BusinessTime.LocalDate(new DateTime(2026, 2, 4, 17, 59, 0, DateTimeKind.Utc)));
        Assert.Equal(new DateTime(2026, 3, 1), BusinessTime.LocalDate(new DateTime(2026, 2, 28, 18, 0, 0, DateTimeKind.Utc)));
    }

    // ------------------------------------------------------------------ newsletter unsubscribe

    [Fact]
    public async Task Newsletter_unsubscribe_needs_a_valid_signed_token_and_answers_the_same_either_way()
    {
        using var root = new BakkahWebFactory();
        await root.SeedAsync();
        var app = root.WithWebHostBuilder(b => b.UseSetting("RateLimiting:Enabled", "false"));
        var email = "reader-" + Guid.NewGuid().ToString("N")[..6] + "@example.test";
        string token;
        using (var scope = app.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<INewsletterSubscriberService>().ConfirmSubscriptionAsync(email, "test");
            var tokens = scope.ServiceProvider.GetRequiredService<IUnsubscribeTokenService>();
            token = tokens.Create(email);
            Assert.Equal(email, tokens.Validate(token));
            Assert.Null(tokens.Validate(token + "x"));
            Assert.Null(tokens.Validate(null));
        }
        using var client = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        async Task<bool> ActiveAsync()
        {
            using var scope = app.Services.CreateScope();
            return await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().NewsletterSubscribers.AnyAsync(s => s.Email == email && s.IsActive);
        }

        // An address alone proves nothing, and the answer does not reveal whether it exists.
        var byEmail = await client.PostAsJsonAsync("/api/newsletterapi/unsubscribe", new { email });
        var forged = await client.PostAsJsonAsync("/api/newsletterapi/unsubscribe", new { token = "not-a-token" });
        Assert.True(await ActiveAsync());
        Assert.Equal(await byEmail.Content.ReadAsStringAsync(), await forged.Content.ReadAsStringAsync());

        var link = await client.GetAsync("/api/newsletterapi/unsubscribe?token=" + Uri.EscapeDataString(token));
        Assert.Equal(HttpStatusCode.OK, link.StatusCode);
        Assert.False(await ActiveAsync());
    }

    // ------------------------------------------------------------------ private uploads

    [Theory]
    [InlineData("/uploads/cv/x.pdf", null, 404)]
    [InlineData("/uploads/cv/x.pdf", "none", 403)]
    [InlineData("/uploads/cv/x.pdf", "careers", 404)]            // passes the gate, the file does not exist
    [InlineData("/uploads/agent-applications/u/x.pdf", "careers", 403)]
    [InlineData("/uploads/agent-applications/u/x.pdf", "agents", 404)]
    [InlineData("/uploads/cv/x.pdf", "agents", 403)]
    [InlineData("/uploads/other/x.pdf", "agents", 403)]
    [InlineData("/uploads/cv/x.pdf", "super", 404)]
    [InlineData("/uploads/other/x.pdf", "super", 403)]           // unknown private folders stay closed
    public async Task Private_uploads_are_gated_by_permission_not_by_a_role_name(string url, string? who, int expected)
    {
        using var root = new BakkahWebFactory();
        var app = T4.Open(root, headerAuth: true);
        await T4.SeedAsync(app);

        string? userId = null;
        if (who != null)
        {
            using var scope = app.Services.CreateScope();
            var sp = scope.ServiceProvider;
            var um = sp.GetRequiredService<UserManager<ApplicationUser>>();
            var email = $"up-{Guid.NewGuid():N}@example.test";
            var user = new ApplicationUser { UserName = email, Email = email, FirstName = "U", LastName = "P", EmailConfirmed = true, IsActive = true };
            Assert.True((await um.CreateAsync(user, "Test-Pass-123!")).Succeeded);
            if (who == "super") Assert.True((await um.AddToRoleAsync(user, RoleNames.SuperAdmin)).Succeeded);
            else if (who != "none")
            {
                var perm = who == "careers" ? Permissions.Careers.Applications : Permissions.Agents.Applications;
                var role = "Uploads " + who + Guid.NewGuid().ToString("N")[..5];
                Assert.True((await sp.GetRequiredService<IRolePermissionService>().CreateRoleAsync(role, new[] { perm })).Success);
                Assert.True((await um.AddToRoleAsync(user, role)).Succeeded);
            }
            sp.GetRequiredService<IPermissionService>().InvalidateAll();
            userId = user.Id;
        }

        var response = await T4.Client(app, userId).GetAsync(url);
        Assert.Equal(expected, (int)response.StatusCode);
    }

    // ------------------------------------------------------------------ preview, CSP, menus, hard-coded identities

    [Fact]
    public async Task Email_template_preview_is_a_sandboxed_iframe_that_never_runs_stored_html()
    {
        using var root = new BakkahWebFactory();
        var app = T4.Open(root, headerAuth: true);
        await T4.SeedAsync(app);
        int id; string admin;
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var template = new EmailTemplate { Name = "Evil", Subject = "S", Body = "<p>hi</p><script>alert(1)</script>" };
            db.EmailTemplates.Add(template);
            await db.SaveChangesAsync();
            id = template.Id;
            var um = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var email = $"sa-{Guid.NewGuid():N}@example.test";
            var user = new ApplicationUser { UserName = email, Email = email, FirstName = "S", LastName = "A", EmailConfirmed = true, IsActive = true };
            Assert.True((await um.CreateAsync(user, "Test-Pass-123!")).Succeeded);
            Assert.True((await um.AddToRoleAsync(user, RoleNames.SuperAdmin)).Succeeded);
            scope.ServiceProvider.GetRequiredService<IPermissionService>().InvalidateAll();
            admin = user.Id;
        }

        var response = await T4.Client(app, admin).GetAsync("/Admin/EmailTemplates/Preview/" + id);
        var html = await response.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("sandbox=\"\"", html);
        Assert.Contains("srcdoc=", html);
        Assert.DoesNotContain("<script>alert(1)</script>", html);   // stored HTML is attribute-encoded, not injected
        Assert.DoesNotContain("doc.write", html);
    }

    [Fact]
    public async Task The_content_security_policy_header_is_on_by_default()
    {
        using var root = new BakkahWebFactory();
        await root.SeedAsync();
        var app = root.WithWebHostBuilder(b => b.UseSetting("RateLimiting:Enabled", "false"));
        var response = await app.CreateClient().GetAsync("/");
        Assert.True(response.Headers.Contains("Content-Security-Policy"));
        var csp = string.Join(" ", response.Headers.GetValues("Content-Security-Policy"));
        Assert.Contains("script-src 'self' 'nonce-", csp);
        Assert.DoesNotContain("fonts.googleapis.com", csp);
    }

    [Fact]
    public void Every_menu_item_points_to_an_action_that_exists()
    {
        var web = typeof(Program).Assembly;
        var missing = new List<string>();
        foreach (var item in AdminMenuCatalog.Items)
        {
            var type = web.GetTypes().FirstOrDefault(t => t.Name == item.Controller + "Controller"
                && t.Namespace != null && t.Namespace.Contains(item.Area, StringComparison.OrdinalIgnoreCase));
            if (type == null) { missing.Add($"{item.Key}: controller {item.Area}/{item.Controller}"); continue; }
            var hasAction = type.GetMethods(BindingFlags.Public | BindingFlags.Instance)
                .Any(m => string.Equals(m.Name, item.Action, StringComparison.OrdinalIgnoreCase));
            if (!hasAction) missing.Add($"{item.Key}: action {item.Controller}.{item.Action}");
        }
        Assert.True(missing.Count == 0, string.Join("; ", missing));
    }

    [Fact]
    public void No_agent_is_hidden_by_a_hard_coded_identity()
    {
        Assert.True(PublicAgentFilter.IsPubliclyVisible("Administrator", "someone@example.test", "01700000000", null));
        var source = File.ReadAllText(Path.Combine(TestPaths.RepoRoot, "src", "BakkahHolding.Application", "Common", "PublicAgentFilter.cs"));
        Assert.DoesNotContain("@gmail.com", source);
        Assert.DoesNotContain("HiddenPhones", source);
    }

    [Fact]
    public void Legacy_navy_gold_and_old_fonts_are_gone_from_shipped_assets()
    {
        var web = Path.Combine(TestPaths.RepoRoot, "src", "BakkahHolding.Web", "wwwroot");
        var libFolder = Path.DirectorySeparatorChar + "lib" + Path.DirectorySeparatorChar;
        foreach (var file in Directory.EnumerateFiles(web, "*.*", SearchOption.AllDirectories)
                     .Where(f => f.EndsWith(".css") || f.EndsWith(".js"))
                     .Where(f => !f.Contains(libFolder)))
        {
            var text = File.ReadAllText(file);
            Assert.DoesNotContain("#061058", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("#d4af37", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Barlow", text, StringComparison.OrdinalIgnoreCase);
        }
        Assert.False(File.Exists(Path.Combine(web, "site.webmanifest")), "the manifest is served from settings, not a static file");
    }
}
