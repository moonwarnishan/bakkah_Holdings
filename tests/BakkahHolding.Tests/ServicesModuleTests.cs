using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Infrastructure.Data;
using BakkahHolding.Infrastructure.Services.ServiceMarketplace;
using BakkahHolding.Tests.Infrastructure;

namespace BakkahHolding.Tests;

public class ServicesModuleTests : IClassFixture<BakkahWebFactory>
{
    private readonly BakkahWebFactory _factory;

    public ServicesModuleTests(BakkahWebFactory factory)
    {
        _factory = factory;
        factory.SeedAsync().GetAwaiter().GetResult();
    }

    [Fact]
    public void Services_i18n_files_have_identical_keys()
    {
        static HashSet<string> Keys(string lang)
        {
            var json = File.ReadAllText(TestPaths.WebProject("Resources", "i18n", lang, "services.json"));
            return JsonSerializer.Deserialize<Dictionary<string, string>>(json)!.Keys.ToHashSet();
        }
        var en = Keys("en");
        var bn = Keys("bn");
        Assert.NotEmpty(en);
        Assert.Empty(en.Except(bn));
        Assert.Empty(bn.Except(en));
        Assert.All(en, k => Assert.StartsWith("services.", k));
    }

    [Fact]
    public async Task Production_seed_creates_unpriced_starter_catalog()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        // Starter services exist in both languages and carry no price (admins set prices).
        var starter = await db.ServiceItems.IgnoreQueryFilters().Where(i => i.Category!.Slug == "painting").ToListAsync();
        Assert.NotEmpty(starter);
        Assert.All(starter, i => { Assert.Null(i.BasePrice); Assert.False(string.IsNullOrWhiteSpace(i.NameBn)); });
    }

    [Fact]
    public async Task Catalog_generates_unique_slugs_and_hides_inactive_items_from_the_public()
    {
        using var scope = _factory.Services.CreateScope();
        var catalog = scope.ServiceProvider.GetRequiredService<IServiceCatalogService>();

        var cat = await catalog.SaveCategoryAsync(new ServiceCategory { NameEn = "Catalog Test", NameBn = "ক্যাটালগ টেস্ট" });
        var cat2 = await catalog.SaveCategoryAsync(new ServiceCategory { NameEn = "Catalog Test" });
        Assert.NotEqual(cat.Slug, cat2.Slug);

        var visible = await catalog.SaveItemAsync(new ServiceItem { ServiceCategoryId = cat.Id, NameEn = "Visible", BasePrice = 500m, RequirePaymentOnRequest = true });
        var hidden = await catalog.SaveItemAsync(new ServiceItem { ServiceCategoryId = cat.Id, NameEn = "Hidden", IsActive = false });
        var quote = await catalog.SaveItemAsync(new ServiceItem { ServiceCategoryId = cat.Id, NameEn = "Quote only", RequirePaymentOnRequest = true });
        Assert.False(quote.RequirePaymentOnRequest); // online payment needs a price

        Assert.NotNull(await catalog.GetItemBySlugAsync(cat.Slug, visible.Slug));
        Assert.Null(await catalog.GetItemBySlugAsync(cat.Slug, hidden.Slug));

        var publicCategory = await catalog.GetCategoryBySlugAsync(cat.Slug);
        Assert.NotNull(publicCategory);
        Assert.DoesNotContain(publicCategory!.Items, i => i.Id == hidden.Id);

        await Assert.ThrowsAsync<ArgumentException>(() => catalog.SaveItemAsync(new ServiceItem { ServiceCategoryId = cat.Id, NameEn = "Bad", BasePrice = -1m }));

        await catalog.DeleteCategoryAsync(cat.Id, "tests");
        Assert.Null(await catalog.GetCategoryBySlugAsync(cat.Slug));
        Assert.Null(await catalog.GetItemBySlugAsync(cat.Slug, visible.Slug));
    }

    [Fact]
    public async Task Request_lifecycle_enforces_ownership_roles_and_status_rules()
    {
        using var scope = _factory.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var catalog = sp.GetRequiredService<IServiceCatalogService>();
        var requests = sp.GetRequiredService<IServiceRequestService>();
        var users = sp.GetRequiredService<UserManager<ApplicationUser>>();

        var customer = await CreateUserAsync(users, "svc.customer", null);
        var stranger = await CreateUserAsync(users, "svc.stranger", null);
        var provider = await CreateUserAsync(users, "svc.provider", RoleNames.ServiceProvider);
        var otherProvider = await CreateUserAsync(users, "svc.provider2", RoleNames.ServiceProvider);

        var cat = await catalog.SaveCategoryAsync(new ServiceCategory { NameEn = "Lifecycle Test" });
        var item = await catalog.SaveItemAsync(new ServiceItem { ServiceCategoryId = cat.Id, NameEn = "Quote service" });

        // validation
        var bad = await requests.SubmitAsync(new SubmitServiceRequest(item.Id, customer.Id, "A", "abc", null, "x", null, null, null));
        Assert.False(bad.Success);
        var past = await requests.SubmitAsync(new SubmitServiceRequest(item.Id, customer.Id, "Customer One", "01700000000", null, "House 1, Road 2", null, DateTime.Today.AddDays(-30), null));
        Assert.False(past.Success);

        var submit = await requests.SubmitAsync(new SubmitServiceRequest(
            item.Id, customer.Id, "Customer One", "01700000000", "customer@example.test", "House 1, Road 2", null, DateTime.Today.AddDays(2), "note"));
        Assert.True(submit.Success);
        var id = submit.Request!.Id;
        Assert.Equal(ServiceRequestStatus.New, submit.Request.Status);
        Assert.StartsWith("SR-", submit.Request.ReferenceNo);

        // ownership: the stranger cannot read or change it
        Assert.Null(await requests.GetForUserAsync(id, stranger.Id));
        Assert.NotNull(await requests.GetForUserAsync(id, customer.Id));
        Assert.False((await requests.CancelAsync(id, stranger.Id, false, null)).Success);
        Assert.False((await requests.ConfirmAsync(id, stranger.Id, false)).Success);
        Assert.Empty(await requests.ListForUserAsync(stranger.Id));

        // quote rules
        Assert.False((await requests.QuoteAsync(id, 0m, "admin")).Success);
        Assert.True((await requests.QuoteAsync(id, 2500.506m, "admin")).Success);
        var quoted = await requests.GetAsync(id);
        Assert.Equal(ServiceRequestStatus.Quoted, quoted!.Status);
        Assert.Equal(2500.51m, quoted.QuotedAmount);

        // a quoted (not yet confirmed) request cannot be assigned, and only provider-role users can be assigned
        Assert.False((await requests.AssignAsync(id, provider.Id, "admin")).Success);
        Assert.True((await requests.ConfirmAsync(id, customer.Id, false)).Success);
        Assert.False((await requests.AssignAsync(id, stranger.Id, "admin")).Success);
        Assert.True((await requests.AssignAsync(id, provider.Id, "admin")).Success);

        // provider dashboard shows only their own requests
        var mine = await requests.ListForProviderAsync(provider.Id, null);
        Assert.Contains(mine.Items, r => r.Id == id);
        var theirs = await requests.ListForProviderAsync(otherProvider.Id, null);
        Assert.DoesNotContain(theirs.Items, r => r.Id == id);
        Assert.False((await requests.UpdateByProviderAsync(id, otherProvider.Id, ServiceRequestStatus.Completed, null)).Success);

        // provider may only move forward through InProgress / Completed
        Assert.False((await requests.UpdateByProviderAsync(id, provider.Id, ServiceRequestStatus.Cancelled, null)).Success);
        Assert.True((await requests.UpdateByProviderAsync(id, provider.Id, ServiceRequestStatus.InProgress, "started")).Success);
        Assert.True((await requests.UpdateByProviderAsync(id, provider.Id, ServiceRequestStatus.Completed, "done")).Success);
        var done = await requests.GetAsync(id);
        Assert.Equal(ServiceRequestStatus.Completed, done!.Status);
        Assert.NotNull(done.CompletedAt);

        // a completed request can no longer be cancelled by the customer
        Assert.False((await requests.CancelAsync(id, customer.Id, false, null)).Success);

        // notifications were stored for the customer
        var db = sp.GetRequiredService<ApplicationDbContext>();
        Assert.True(await db.UserNotifications.AnyAsync(n => n.UserId == customer.Id));
        Assert.True(await db.UserNotifications.AnyAsync(n => n.UserId == provider.Id));

        // provider options list holds provider-role users only
        var options = await requests.GetProviderOptionsAsync();
        Assert.Contains(options, o => o.UserId == provider.Id);
        Assert.DoesNotContain(options, o => o.UserId == customer.Id);
    }

    [Fact]
    public async Task Fixed_price_request_takes_amount_from_catalog_and_settlement_is_idempotent()
    {
        using var scope = _factory.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var catalog = sp.GetRequiredService<IServiceCatalogService>();
        var requests = sp.GetRequiredService<IServiceRequestService>();
        var users = sp.GetRequiredService<UserManager<ApplicationUser>>();
        var handler = sp.GetServices<IPaymentSettlementHandler>().OfType<ServicePaymentSettlementHandler>().Single();

        var customer = await CreateUserAsync(users, "svc.payer", null);
        var cat = await catalog.SaveCategoryAsync(new ServiceCategory { NameEn = "Payment Test" });
        var item = await catalog.SaveItemAsync(new ServiceItem { ServiceCategoryId = cat.Id, NameEn = "Fixed", BasePrice = 1500m, RequirePaymentOnRequest = true });

        var submit = await requests.SubmitAsync(new SubmitServiceRequest(
            item.Id, customer.Id, "Payer One", "01711111111", null, "Flat 5, Block B", null, null, null));
        Assert.True(submit.Success);
        var id = submit.Request!.Id;
        Assert.Equal(ServiceRequestStatus.Quoted, submit.Request.Status);
        Assert.Equal(1500m, submit.Request.QuotedAmount);

        // the customer cannot confirm a pay-online request without paying
        Assert.False((await requests.ConfirmAsync(id, customer.Id, false)).Success);

        // a payment below the server-side amount is ignored
        await handler.HandleAsync(new PaymentSettlement(901, "TRAN-LOW", PaymentPurposeType.Service, id, 10m, "BDT", customer.Id, PaymentStatus.Paid));
        Assert.False((await requests.GetAsync(id))!.IsPaid);

        var paid = new PaymentSettlement(902, "TRAN-OK", PaymentPurposeType.Service, id, 1500m, "BDT", customer.Id, PaymentStatus.Paid);
        await handler.HandleAsync(paid);
        await handler.HandleAsync(paid); // idempotent
        var after = await requests.GetAsync(id);
        Assert.True(after!.IsPaid);
        Assert.Equal(902, after.PaymentId);
        Assert.Equal(ServiceRequestStatus.Confirmed, after.Status);
        Assert.Equal(1500m, after.FinalAmount);

        // a second successful payment is flagged once for the admin and does not replace the first
        var duplicate = new PaymentSettlement(903, "TRAN-DUP", PaymentPurposeType.Service, id, 1500m, "BDT", customer.Id, PaymentStatus.Paid);
        await handler.HandleAsync(duplicate);
        await handler.HandleAsync(duplicate);
        var flagged = await requests.GetAsync(id);
        Assert.Equal(902, flagged!.PaymentId);
        Assert.Equal(1, CountOccurrences(flagged.AdminNotes, "TRAN-DUP"));

        // a paid request cannot be rejected or re-quoted
        Assert.False((await requests.RejectAsync(id, "admin", null)).Success);
        Assert.False((await requests.QuoteAsync(id, 99m, "admin")).Success);
    }

    [Fact]
    public async Task Demo_seed_adds_five_categories_and_is_idempotent()
    {
        using var factory = BakkahWebFactory.WithDemoSeed();
        await factory.SeedAsync();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await ServicesDemoSeed.SeedAsync(db);
        await ServicesDemoSeed.SeedAsync(db);
        var slugs = await db.ServiceCategories.Select(c => c.Slug).ToListAsync();
        foreach (var expected in new[] { "ac-servicing", "plumbing", "electrical", "cleaning", "painting" })
            Assert.Single(slugs, s => s == expected);
    }

    [Fact]
    public async Task Public_pages_are_anonymous_and_request_and_provider_pages_require_login()
    {
        using var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var list = await client.GetAsync("/services");
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);

        var missing = await client.GetAsync("/services/no-such-category");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);

        var request = await client.GetAsync("/services/request/1");
        Assert.Equal(HttpStatusCode.Redirect, request.StatusCode);
        Assert.Contains("login", request.Headers.Location!.ToString(), StringComparison.OrdinalIgnoreCase);

        foreach (var path in new[] { "/User/ProviderRequests", "/User/ServiceRequests", "/Admin/ServiceRequests", "/Admin/ServiceItems", "/Admin/ServiceCategories" })
        {
            var response = await client.GetAsync(path);
            Assert.True(response.StatusCode is HttpStatusCode.Redirect or HttpStatusCode.Forbidden, $"{path} returned {response.StatusCode}");
        }
    }

    private static async Task<ApplicationUser> CreateUserAsync(UserManager<ApplicationUser> users, string name, string? role)
    {
        var user = new ApplicationUser
        {
            UserName = name + "@example.test", Email = name + "@example.test", EmailConfirmed = true,
            FirstName = name, LastName = "Tester"
        };
        var created = await users.CreateAsync(user, "Test-User-Pass-123!");
        Assert.True(created.Succeeded, string.Join(";", created.Errors.Select(e => e.Description)));
        if (role != null) Assert.True((await users.AddToRoleAsync(user, role)).Succeeded);
        return user;
    }

    private static int CountOccurrences(string? text, string value)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        var count = 0;
        var index = 0;
        while ((index = text.IndexOf(value, index, StringComparison.Ordinal)) >= 0) { count++; index += value.Length; }
        return count;
    }
}
