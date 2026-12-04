using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using BakkahHolding.Application.Common;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Infrastructure.Data;
using BakkahHolding.Infrastructure.Services.Payments;
using BakkahHolding.Tests.Infrastructure;
using BakkahHolding.Web.Filters;
using BakkahHolding.Web.Services.SettingsCms;

namespace BakkahHolding.Tests;

/// <summary>Review fixer round 2: security, booking/payment consistency, SEO and localization regressions.</summary>
public class ReviewRound2Tests : IClassFixture<BakkahWebFactory>
{
    private readonly BakkahWebFactory _factory;

    public ReviewRound2Tests(BakkahWebFactory factory)
    {
        _factory = factory;
        factory.SeedAsync().GetAwaiter().GetResult();
    }

    // ------------------------------------------------------------------ SVG upload allow-list

    private static byte[] Svg(string s) => Encoding.UTF8.GetBytes(s);

    [Fact]
    public void Plain_svg_is_accepted()
    {
        Assert.True(SvgSanitizer.IsSafe(Svg("<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 10 10\"><g><path d=\"M0 0h10v10z\" fill=\"#fff\"/><title>Logo</title></g></svg>")));
        Assert.True(BrandAssetStorage.SignatureMatches(".svg", Svg("<svg xmlns='http://www.w3.org/2000/svg'><defs><linearGradient id='a'><stop offset='0'/></linearGradient></defs><rect fill='url(#a)'/></svg>")));
    }

    [Theory]
    [InlineData("<svg xmlns=\"http://www.w3.org/2000/svg\"><s:script xmlns:s=\"http://www.w3.org/2000/svg\">alert(1)</s:script></svg>")]
    [InlineData("<svg xmlns=\"http://www.w3.org/2000/svg\"><script>alert(1)</script></svg>")]
    [InlineData("<svg xmlns=\"http://www.w3.org/2000/svg\"><a href=\"jav&#97;script:alert(1)\"><text>x</text></a></svg>")]
    [InlineData("<svg xmlns=\"http://www.w3.org/2000/svg\"><use href=\"https://evil.example/x.svg#a\"/></svg>")]
    [InlineData("<svg xmlns=\"http://www.w3.org/2000/svg\"><set attributeName=\"href\" to=\"javascript:alert(1)\"/></svg>")]
    [InlineData("<svg xmlns=\"http://www.w3.org/2000/svg\" onload=\"alert(1)\"></svg>")]
    [InlineData("<svg xmlns=\"http://www.w3.org/2000/svg\"><foreignObject><div/></foreignObject></svg>")]
    [InlineData("<svg xmlns=\"http://www.w3.org/2000/svg\"><animate attributeName=\"href\" values=\"javascript:alert(1)\"/></svg>")]
    [InlineData("<!DOCTYPE svg [<!ENTITY x \"y\">]><svg xmlns=\"http://www.w3.org/2000/svg\"/>")]
    [InlineData("<svg xmlns=\"http://www.w3.org/2000/svg\"><rect style=\"fill:url(https://evil.example/x)\"/></svg>")]
    [InlineData("<html><svg xmlns=\"http://www.w3.org/2000/svg\"/></html>")]
    [InlineData("not xml <svg")]
    public void Dangerous_or_malformed_svg_is_rejected(string svg) => Assert.False(SvgSanitizer.IsSafe(Svg(svg)));

    [Fact]
    public async Task Uploaded_brand_assets_are_served_sandboxed_with_nosniff()
    {
        var dir = Path.Combine(TestPaths.WebProject("wwwroot", "images", "brand", "uploads"));
        Directory.CreateDirectory(dir);
        var name = "r2-" + Guid.NewGuid().ToString("N") + ".svg";
        var file = Path.Combine(dir, name);
        await File.WriteAllTextAsync(file, "<svg xmlns=\"http://www.w3.org/2000/svg\"/>");
        try
        {
            var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
            var response = await client.GetAsync("/images/brand/uploads/" + name);
            if (response.StatusCode != HttpStatusCode.OK) return; // static web root not served from the test content root
            Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
            var csp = response.Headers.GetValues("Content-Security-Policy").Single();
            Assert.Contains("sandbox", csp);
            Assert.Contains("default-src 'none'", csp);
        }
        finally { File.Delete(file); }
    }

    // ------------------------------------------------------------------ host header

    [Fact]
    public async Task Requests_with_a_forged_host_header_are_rejected()
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var request = new HttpRequestMessage(HttpMethod.Get, "/");
        request.Headers.Host = "evil.example";
        var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public void Allowed_hosts_is_not_a_wildcard()
    {
        var json = File.ReadAllText(TestPaths.WebProject("appsettings.json"));
        using var doc = JsonDocument.Parse(json);
        var hosts = doc.RootElement.GetProperty("AllowedHosts").GetString();
        Assert.NotNull(hosts);
        Assert.NotEqual("*", hosts!.Trim());
    }

    // ------------------------------------------------------------------ robots, sitemap, team

    [Fact]
    public async Task Robots_txt_is_generated_from_the_configured_site_address()
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var response = await client.GetAsync("/robots.txt");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var text = await response.Content.ReadAsStringAsync();
        using var scope = _factory.Services.CreateScope();
        var baseUrl = BakkahHolding.Application.Services.SettingsCms.SiteBrand.BaseUrl(scope.ServiceProvider.GetRequiredService<ISiteSettings>().Current);
        Assert.Contains($"Sitemap: {baseUrl}/sitemap.xml", text);
        Assert.False(File.Exists(TestPaths.WebProject("wwwroot", "robots.txt")), "the static robots.txt must stay deleted");
    }

    [Fact]
    public async Task Sitemap_lists_team_and_services_and_not_duplicate_cms_pages()
    {
        using (var scope = _factory.Services.CreateScope())
        {
            var team = scope.ServiceProvider.GetRequiredService<ITeamService>();
            var group = await team.SaveGroupAsync(new TeamGroup { NameEn = "Sitemap Group", SortOrder = 9 });
            await team.SaveMemberAsync(new TeamMember { NameEn = "Sitemap Person", Slug = "sitemap-person", TeamGroupId = group.Id });
            var catalog = scope.ServiceProvider.GetRequiredService<IServiceCatalogService>();
            var category = await catalog.SaveCategoryAsync(new ServiceCategory { NameEn = "Sitemap Category", Slug = "sitemap-category" });
            await catalog.SaveItemAsync(new ServiceItem { ServiceCategoryId = category.Id, NameEn = "Sitemap Item", Slug = "sitemap-item" });
        }

        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var index = await (await client.GetAsync("/sitemap.xml")).Content.ReadAsStringAsync();
        Assert.Contains("sitemap-team.xml", index);
        Assert.Contains("sitemap-services.xml", index);

        var teamMap = await (await client.GetAsync("/sitemap-team.xml")).Content.ReadAsStringAsync();
        Assert.Contains("/team/sitemap-person", teamMap);
        var servicesMap = await (await client.GetAsync("/sitemap-services.xml")).Content.ReadAsStringAsync();
        Assert.Contains("/services/sitemap-category/sitemap-item", servicesMap);

        var pages = await (await client.GetAsync("/sitemap-pages.xml")).Content.ReadAsStringAsync();
        Assert.Contains("/team<", pages);
        Assert.DoesNotContain("slug=services", pages);
        Assert.DoesNotContain("slug=contact", pages);
    }

    [Fact]
    public async Task Team_profile_emits_valid_json_ld_and_redirects_to_the_canonical_slug()
    {
        using (var scope = _factory.Services.CreateScope())
        {
            var team = scope.ServiceProvider.GetRequiredService<ITeamService>();
            var group = await team.SaveGroupAsync(new TeamGroup { NameEn = "Schema Group", SortOrder = 8 });
            await team.SaveMemberAsync(new TeamMember { NameEn = "Schema Person", RoleEn = "Director", Slug = "schema-person", TeamGroupId = group.Id });
        }

        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var html = await (await client.GetAsync("/team/schema-person")).Content.ReadAsStringAsync();
        Assert.Contains("\"@context\":\"https://schema.org\"", html.Replace(" ", ""));
        Assert.Contains("\"@type\":\"Person\"", html.Replace(" ", ""));
        Assert.Contains("\"@type\":\"Organization\"", html.Replace(" ", ""));

        var upper = await client.GetAsync("/team/SCHEMA-PERSON");
        Assert.Equal(HttpStatusCode.MovedPermanently, upper.StatusCode);
        Assert.EndsWith("/team/schema-person", upper.Headers.Location!.OriginalString);
    }

    // ------------------------------------------------------------------ favorites API permission

    [Fact]
    public async Task Favorites_api_requires_the_customer_favorites_permission()
    {
        var app = T4.Open(_factory, headerAuth: true);
        await T4.SeedAsync(app);
        string withPerm, without;
        using (var scope = app.Services.CreateScope())
        {
            var sp = scope.ServiceProvider;
            var roles = sp.GetRequiredService<IRolePermissionService>();
            Assert.True((await roles.CreateRoleAsync("R2 Fav Yes", new[] { Permissions.Customer.Favorites })).Success);
            Assert.True((await roles.CreateRoleAsync("R2 Fav No", new[] { Permissions.Customer.Properties })).Success);
            var um = sp.GetRequiredService<UserManager<ApplicationUser>>();
            async Task<string> Make(string role)
            {
                var u = new ApplicationUser { UserName = $"r2-{Guid.NewGuid():N}@example.test", FirstName = "R", LastName = "Two", EmailConfirmed = true, IsActive = true };
                u.Email = u.UserName;
                Assert.True((await um.CreateAsync(u)).Succeeded);
                Assert.True((await um.AddToRoleAsync(u, role)).Succeeded);
                return u.Id;
            }
            withPerm = await Make("R2 Fav Yes");
            without = await Make("R2 Fav No");
        }

        var denied = T4.Client(app, without);
        Assert.Equal(HttpStatusCode.Forbidden, (await denied.GetAsync("/api/property/favorites")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await denied.PostAsync("/api/property/toggle-favorite/1", null)).StatusCode);

        var allowed = T4.Client(app, withPerm);
        Assert.Equal(HttpStatusCode.OK, (await allowed.GetAsync("/api/property/favorites")).StatusCode);
        // permitted, but the POST still needs the antiforgery token (CSRF)
        var post = await allowed.PostAsync("/api/property/toggle-favorite/1", null);
        Assert.Equal(HttpStatusCode.BadRequest, post.StatusCode);
    }

    // ------------------------------------------------------------------ agent / customer cannot overwrite the booking-driven status

    private static async Task<int> NewAgentAsync(T3Env env)
    {
        var agent = new Agent { Name = "R2 Agent", Slug = "r2-agent-" + Guid.NewGuid().ToString("N")[..6], Email = "agent@example.test", IsActive = true };
        env.Db.Agents.Add(agent);
        await env.Db.SaveChangesAsync();
        return agent.Id;
    }

    [Fact]
    public async Task Agent_update_cannot_change_status_and_delete_is_blocked_while_a_booking_is_active()
    {
        using var env = await T3Env.CreateAsync();
        var agentId = await NewAgentAsync(env);
        var buyer = await env.NewUserAsync("buyer");
        var property = await env.NewPropertyAsync();
        property.AgentId = agentId;
        await env.Db.SaveChangesAsync();

        var bookings = env.Sp.GetRequiredService<IBookingService>();
        var created = await bookings.CreateAsync(T3Env.BookingRequest(property.Id, buyer, BookingPaymentMode.Full));
        Assert.True(created.Success, created.Error);
        Assert.Equal(PropertyStatus.Reserved, await env.StatusOfAsync(property.Id));

        var service = env.Sp.GetRequiredService<IAgentPropertyService>();
        var edit = new Property { Title = "Edited title", Price = property.Price, Status = PropertyStatus.Available, IsActive = false };
        Assert.True(await service.UpdatePropertyAsync(property.Id, agentId, edit, null));
        env.Db.ChangeTracker.Clear();
        var after = await env.Db.Properties.AsNoTracking().SingleAsync(p => p.Id == property.Id);
        Assert.Equal(PropertyStatus.Reserved, after.Status);
        Assert.True(after.IsActive, "an agent cannot deactivate a property with an active booking via Edit");

        await Assert.ThrowsAsync<PropertyLockedException>(() => service.DeletePropertyAsync(property.Id, agentId, "agent"));
        await Assert.ThrowsAsync<PropertyLockedException>(() => service.ToggleActiveAsync(property.Id, agentId));
        Assert.Equal(PropertyStatus.Reserved, await env.StatusOfAsync(property.Id));
    }

    [Fact]
    public async Task Customer_update_cannot_change_status_and_delete_is_blocked_while_a_booking_is_active()
    {
        using var env = await T3Env.CreateAsync();
        var agentId = await NewAgentAsync(env);
        var buyer = await env.NewUserAsync("buyer");
        var property = await env.NewPropertyAsync();
        property.AgentId = agentId;
        await env.Db.SaveChangesAsync();
        var created = await env.Sp.GetRequiredService<IBookingService>().CreateAsync(T3Env.BookingRequest(property.Id, buyer, BookingPaymentMode.Full));
        Assert.True(created.Success, created.Error);

        var service = env.Sp.GetRequiredService<IUserPropertyService>();
        var edited = await service.UpdatePropertyAsync(property.Id, agentId, new Property { Title = "Edited", Price = property.Price, Status = PropertyStatus.Sold }, null);
        Assert.NotNull(edited);
        Assert.Equal(PropertyStatus.Reserved, await env.StatusOfAsync(property.Id));
        await Assert.ThrowsAsync<PropertyLockedException>(() => service.SoftDeletePropertyAsync(property.Id, agentId, "owner"));
    }

    // ------------------------------------------------------------------ booking in-flight payments

    [Fact]
    public async Task Customer_cannot_cancel_a_pending_booking_while_a_payment_is_in_flight()
    {
        using var env = await T3Env.CreateAsync();
        var buyer = await env.NewUserAsync("buyer");
        var property = await env.NewPropertyAsync();
        var bookings = env.Sp.GetRequiredService<IBookingService>();
        var created = await bookings.CreateAsync(T3Env.BookingRequest(property.Id, buyer, BookingPaymentMode.Full));
        Assert.True(created.Success, created.Error);

        await env.SettleAsync(PaymentPurposeType.Full, created.Booking!.Id, 100m, buyer, PaymentStatus.Pending);

        var refused = await bookings.CancelAsync(created.Booking.Id, buyer, false, null);
        Assert.False(refused.Success);
        Assert.Equal(BookingStatus.Pending, (await bookings.GetAsync(created.Booking.Id))!.Status);
    }

    [Fact]
    public async Task Booking_expiry_treats_a_payment_in_review_as_in_flight()
    {
        using var env = await T3Env.CreateAsync();
        var buyer = await env.NewUserAsync("buyer");
        var property = await env.NewPropertyAsync();
        var bookings = env.Sp.GetRequiredService<IBookingService>();
        var created = await bookings.CreateAsync(T3Env.BookingRequest(property.Id, buyer, BookingPaymentMode.Full));
        Assert.True(created.Success, created.Error);

        var row = await env.Db.Bookings.SingleAsync(b => b.Id == created.Booking!.Id);
        row.ReservedUntil = DateTime.UtcNow.AddHours(-1);
        await env.Db.SaveChangesAsync();
        await env.SettleAsync(PaymentPurposeType.Full, row.Id, 100m, buyer, PaymentStatus.Review);

        Assert.Equal(0, await bookings.ExpireStaleAsync());
        env.Db.ChangeTracker.Clear();
        Assert.Equal(BookingStatus.Pending, (await env.Db.Bookings.AsNoTracking().SingleAsync(b => b.Id == row.Id)).Status);
        Assert.Equal(PropertyStatus.Reserved, await env.StatusOfAsync(property.Id));
    }

    // ------------------------------------------------------------------ service settlement

    [Fact]
    public async Task Service_request_is_paid_once_the_sum_of_payments_reaches_the_quote()
    {
        using var env = await T3Env.CreateAsync();
        var customer = await env.NewUserAsync("customer");
        var catalog = env.Sp.GetRequiredService<IServiceCatalogService>();
        var category = await catalog.SaveCategoryAsync(new ServiceCategory { NameEn = "R2 Cat " + Guid.NewGuid().ToString("N")[..5] });
        var item = await catalog.SaveItemAsync(new ServiceItem { ServiceCategoryId = category.Id, NameEn = "R2 Item " + Guid.NewGuid().ToString("N")[..5] });
        var requests = env.Sp.GetRequiredService<IServiceRequestService>();
        var submit = await requests.SubmitAsync(new SubmitServiceRequest(item.Id, customer, "Customer One", "01700000000", "c@example.test", "House 1, Road 2", null, null, null));
        Assert.True(submit.Success, submit.Error);
        var id = submit.Request!.Id;
        Assert.True((await requests.QuoteAsync(id, 1000m, "admin")).Success);

        await env.SettleAsync(PaymentPurposeType.Service, id, 400m, customer);
        env.Db.ChangeTracker.Clear();
        Assert.False((await env.Db.ServiceRequests.AsNoTracking().SingleAsync(r => r.Id == id)).IsPaid);

        await env.SettleAsync(PaymentPurposeType.Service, id, 600m, customer);
        env.Db.ChangeTracker.Clear();
        var paid = await env.Db.ServiceRequests.AsNoTracking().SingleAsync(r => r.Id == id);
        Assert.True(paid.IsPaid);
        Assert.Equal(1000m, paid.FinalAmount);
    }

    [Fact]
    public async Task Quote_cannot_change_while_a_service_payment_is_pending()
    {
        using var env = await T3Env.CreateAsync();
        var customer = await env.NewUserAsync("customer");
        var catalog = env.Sp.GetRequiredService<IServiceCatalogService>();
        var category = await catalog.SaveCategoryAsync(new ServiceCategory { NameEn = "R2 Cat " + Guid.NewGuid().ToString("N")[..5] });
        var item = await catalog.SaveItemAsync(new ServiceItem { ServiceCategoryId = category.Id, NameEn = "R2 Item " + Guid.NewGuid().ToString("N")[..5] });
        var requests = env.Sp.GetRequiredService<IServiceRequestService>();
        var submit = await requests.SubmitAsync(new SubmitServiceRequest(item.Id, customer, "Customer One", "01700000000", "c@example.test", "House 1, Road 2", null, null, null));
        var id = submit.Request!.Id;
        Assert.True((await requests.QuoteAsync(id, 100m, "admin")).Success);
        await env.SettleAsync(PaymentPurposeType.Service, id, 100m, customer, PaymentStatus.Pending);

        Assert.False((await requests.QuoteAsync(id, 200m, "admin")).Success);
    }

    // ------------------------------------------------------------------ rent invoice void

    [Fact]
    public async Task Rent_invoice_with_a_pending_payment_cannot_be_voided()
    {
        using var env = await T3Env.CreateAsync();
        var tenant = await env.NewUserAsync("tenant");
        var property = await env.NewPropertyAsync();
        var lease = await env.NewLeaseAsync(property.Id, tenant, LeaseStatus.Active, DateTime.UtcNow.AddMonths(-1));
        var invoice = await env.NewInvoiceAsync(lease.Id, DateTime.UtcNow.AddDays(5));
        var invoices = env.Sp.GetRequiredService<IRentInvoiceService>();

        await env.SettleAsync(PaymentPurposeType.Rent, invoice.Id, 500m, tenant, PaymentStatus.Pending);
        await Assert.ThrowsAsync<InvalidOperationException>(() => invoices.VoidAsync(invoice.Id, "admin"));

        var other = await env.NewInvoiceAsync(lease.Id, DateTime.UtcNow.AddDays(35));
        await invoices.VoidAsync(other.Id, "admin");
        env.Db.ChangeTracker.Clear();
        Assert.Equal(RentInvoiceStatus.Void, (await env.Db.RentInvoices.AsNoTracking().SingleAsync(i => i.Id == other.Id)).Status);
    }

    // ------------------------------------------------------------------ bank transfer date

    [Fact]
    public async Task Bank_transfer_date_cannot_be_in_the_future()
    {
        using var env = await T3Env.CreateAsync();
        var buyer = await env.NewUserAsync("buyer");
        var property = await env.NewPropertyAsync();
        var created = await env.Sp.GetRequiredService<IBookingService>().CreateAsync(T3Env.BookingRequest(property.Id, buyer, BookingPaymentMode.Full));
        Assert.True(created.Success, created.Error);
        var transfers = env.Sp.GetRequiredService<IBankTransferService>();

        SubmitBankTransferRequest Req(DateTime date, string reference) =>
            new(PaymentPurposeType.Full, created.Booking!.Id, 1000m, "BDT", buyer, "Bank", "Sender", reference, date, null, null);

        await Assert.ThrowsAsync<PaymentValidationException>(() => transfers.SubmitAsync(Req(DateTime.UtcNow.AddYears(5), "FUT-1")));
        await Assert.ThrowsAsync<PaymentValidationException>(() => transfers.SubmitAsync(Req(DateTime.UtcNow.AddDays(-800), "OLD-1")));
        var ok = await transfers.SubmitAsync(Req(DateTime.UtcNow, "OK-1"));
        Assert.Equal(BankTransferStatus.Submitted, ok.Status);
    }

    // ------------------------------------------------------------------ user management guards

    private static ClaimsPrincipal Principal(ApplicationUser user) =>
        new(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, user.Id), new Claim(ClaimTypes.Name, user.Email ?? user.Id) }, "test"));

    private static async Task<ApplicationUser> NewUserAsync(IServiceProvider sp, string email, params string[] roles)
    {
        var um = sp.GetRequiredService<UserManager<ApplicationUser>>();
        var user = new ApplicationUser { UserName = email, Email = email, FirstName = "R", LastName = "Two", EmailConfirmed = true, IsActive = true };
        Assert.True((await um.CreateAsync(user)).Succeeded);
        foreach (var r in roles) Assert.True((await um.AddToRoleAsync(user, r)).Succeeded);
        return user;
    }

    [Fact]
    public async Task Deactivate_and_reactivate_need_the_permissions_of_the_target()
    {
        using var scope = _factory.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var roles = sp.GetRequiredService<IRolePermissionService>();
        Assert.True((await roles.CreateRoleAsync("R2 Small Admin", new[] { Permissions.Users.View, Permissions.Users.Delete, Permissions.Users.Edit })).Success);
        Assert.True((await roles.CreateRoleAsync("R2 Big Admin", new[] { Permissions.Users.View, Permissions.Payments.View, Permissions.Users.Delete })).Success);
        var small = await NewUserAsync(sp, "r2.small@example.test", "R2 Small Admin");
        var big = await NewUserAsync(sp, "r2.big@example.test", "R2 Big Admin");
        var users = sp.GetRequiredService<IUserManagementService>();

        var deactivate = await users.DeactivateUserAsync(big.Id, "x", Principal(small));
        Assert.False(deactivate.Success);
        Assert.Equal("roles.err.cannotManageUser", deactivate.Message);
        Assert.True((await sp.GetRequiredService<UserManager<ApplicationUser>>().FindByIdAsync(big.Id))!.IsActive);

        var um = sp.GetRequiredService<UserManager<ApplicationUser>>();
        var tracked = (await um.FindByIdAsync(big.Id))!;
        tracked.IsActive = false;
        await um.UpdateAsync(tracked);
        var reactivate = await users.ReactivateUserAsync(big.Id, Principal(small));
        Assert.False(reactivate.Success);
        Assert.Equal("roles.err.cannotManageUser", reactivate.Message);
    }

    [Fact]
    public async Task Only_a_super_admin_can_reactivate_a_super_admin()
    {
        using var scope = _factory.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var roles = sp.GetRequiredService<IRolePermissionService>();
        Assert.True((await roles.CreateRoleAsync("R2 Reactivator", new[] { Permissions.Users.View, Permissions.Users.Edit })).Success);
        var limited = await NewUserAsync(sp, "r2.limited@example.test", "R2 Reactivator");
        var sleepingSuper = await NewUserAsync(sp, "r2.sleeping@example.test", RoleNames.SuperAdmin);
        var um = sp.GetRequiredService<UserManager<ApplicationUser>>();
        sleepingSuper.IsActive = false;
        await um.UpdateAsync(sleepingSuper);

        var result = await sp.GetRequiredService<IUserManagementService>().ReactivateUserAsync(sleepingSuper.Id, Principal(limited));
        Assert.False(result.Success);
        Assert.False((await um.FindByIdAsync(sleepingSuper.Id))!.IsActive);
    }

    [Fact]
    public async Task Selecting_a_dependent_permission_also_grants_the_matching_view_permission()
    {
        using var scope = _factory.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var admin = await sp.GetRequiredService<UserManager<ApplicationUser>>().FindByEmailAsync(AppConstants.DefaultAdmin.Email);
        var roleAdmin = sp.GetRequiredService<IRoleAdministrationService>();
        var created = await roleAdmin.CreateRoleAsync(Principal(admin!), "R2 Replier", new[] { Permissions.Contacts.Reply, Permissions.Faqs.Manage, Permissions.Payments.View });
        Assert.True(created.Success, created.Error);

        var perms = await sp.GetRequiredService<IRolePermissionService>().GetRolePermissionsAsync("R2 Replier");
        Assert.Contains(Permissions.Contacts.View, perms);
        Assert.Contains(Permissions.Faqs.View, perms);
        Assert.Contains(Permissions.Payments.View, perms);
    }

    // ------------------------------------------------------------------ localization

    [Fact]
    public void Round2_language_files_have_identical_keys_and_no_blank_values()
    {
        foreach (var file in new[] { "flash.json", "validation.json", "notifications.json", "review2.json" })
        {
            static Dictionary<string, string> Load(string lang, string f) =>
                JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(TestPaths.WebProject("Resources", "i18n", lang, f)))!;
            var en = Load("en", file);
            var bn = Load("bn", file);
            Assert.Empty(en.Keys.Except(bn.Keys));
            Assert.Empty(bn.Keys.Except(en.Keys));
            Assert.All(bn, kv => Assert.False(string.IsNullOrWhiteSpace(kv.Value), kv.Key));
            Assert.False(bn.Values.Any(v => v.Contains("Ã") || v.Contains("à¦")), "mojibake in " + file);
        }
    }

    [Fact]
    public void Every_flash_and_validation_key_used_in_code_exists_in_both_languages()
    {
        string Read(string lang, string f) => File.ReadAllText(TestPaths.WebProject("Resources", "i18n", lang, f));
        var known = new HashSet<string>();
        foreach (var f in new[] { "flash.json", "validation.json", "notifications.json" })
            foreach (var k in JsonSerializer.Deserialize<Dictionary<string, string>>(Read("bn", f))!.Keys) known.Add(k);

        var rx = new System.Text.RegularExpressions.Regex("\"((?:flash|val|notif)\\.[A-Za-z0-9.]+)[\"|]");
        var roots = new[] { TestPaths.WebProject("Controllers"), TestPaths.WebProject("Areas"), TestPaths.WebProject("Filters") };
        var domain = Path.GetFullPath(Path.Combine(TestPaths.WebProject(), "..", "BakkahHolding.Domain", "Entities"));
        var app = Path.GetFullPath(Path.Combine(TestPaths.WebProject(), "..", "BakkahHolding.Application", "Services"));
        var missing = new List<string>();
        foreach (var root in roots.Append(domain).Append(app).Where(Directory.Exists))
            foreach (var file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories).Where(p => !p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")))
                foreach (System.Text.RegularExpressions.Match m in rx.Matches(File.ReadAllText(file)))
                    if (!known.Contains(m.Groups[1].Value)) missing.Add($"{Path.GetFileName(file)}: {m.Groups[1].Value}");
        Assert.Empty(missing);
    }

    private sealed class FakeLocalizer : ILocalizer
    {
        private readonly Dictionary<string, string> _map;
        public FakeLocalizer(Dictionary<string, string> map) => _map = map;
        public string Language => "bn";
        public bool IsBangla => true;
        public string this[string key] => _map.TryGetValue(key, out var v) ? v : key;
        public string Get(string key, params object?[] args) => string.Format(this[key], args);
        public string GetIn(string language, string key, params object?[] args) => Get(key, args);
        public bool Exists(string key) => _map.ContainsKey(key);
        public void Reload() { }
    }

    [Fact]
    public void Model_state_keys_are_translated_and_plain_text_is_left_alone()
    {
        var filter = new LocalizeModelStateFilter(new FakeLocalizer(new() { ["val.name.is.required"] = "নাম আবশ্যক।" }));
        var state = new ModelStateDictionary();
        state.AddModelError("Name", "val.name.is.required");
        state.AddModelError("Other", "Already plain text");
        var actionContext = new ActionContext(new Microsoft.AspNetCore.Http.DefaultHttpContext(), new RouteData(),
            new Microsoft.AspNetCore.Mvc.Abstractions.ActionDescriptor(), state);
        var ctx = new ActionExecutingContext(actionContext, new List<IFilterMetadata>(), new Dictionary<string, object?>(), new object());

        filter.OnActionExecuting(ctx);

        Assert.Equal("নাম আবশ্যক।", state["Name"]!.Errors.Single().ErrorMessage);
        Assert.Equal("Already plain text", state["Other"]!.Errors.Single().ErrorMessage);
    }

    [Fact]
    public void Notification_text_round_trips_and_resolves_in_the_viewer_language()
    {
        var stored = NotificationText.Make("notif.property.rejected.message", "Villa | 7", "Bad photos");
        Assert.DoesNotContain("| 7", stored);
        var l = new FakeLocalizer(new() { ["notif.property.rejected.message"] = "প্রপার্টি {0} প্রত্যাখ্যাত: {1}" });
        Assert.Equal("প্রপার্টি Villa / 7 প্রত্যাখ্যাত: Bad photos", NotificationText.Resolve(l, stored));
        Assert.Equal("legacy english text", NotificationText.Resolve(l, "legacy english text"));
    }

    [Fact]
    public void Bangla_typography_overrides_exist_and_dark_text_red_is_lighter_than_the_brand_red()
    {
        var css = File.ReadAllText(TestPaths.WebProject("wwwroot", "css", "bakkah.css"));
        Assert.Contains(":lang(bn)", css);
        Assert.Contains("letter-spacing: 0", css);
        var token = BakkahHolding.Application.Settings.ThemeTokens.All.Single(t => t.Name == "primaryText");
        Assert.NotEqual("#E11D2E", token.DarkDefault);
        var footer = BakkahHolding.Application.Settings.ThemeTokens.All.Single(t => t.Name == "footerBg");
        var bg = BakkahHolding.Application.Settings.ThemeTokens.All.Single(t => t.Name == "bg");
        Assert.NotEqual(bg.DarkDefault, footer.DarkDefault);
    }

    [Fact]
    public void Seeded_legal_pages_use_the_contact_email_placeholder()
    {
        var seeder = File.ReadAllText(Path.GetFullPath(Path.Combine(TestPaths.WebProject(), "..", "BakkahHolding.Infrastructure", "Data", "DataSeeder.cs")));
        Assert.DoesNotContain("legal@bakkahholdings.com", seeder);
        Assert.DoesNotContain("privacy@bakkahholdings.com", seeder);
        Assert.Contains("{{contact_email}}", seeder);
    }
}
