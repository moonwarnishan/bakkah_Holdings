using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Infrastructure.Data;

namespace BakkahHolding.Tests;

/// <summary>T3: service request status flow, provider isolation and customer isolation (real services, EF InMemory).</summary>
public class T3ServiceRequestTests
{
    private static async Task<ServiceItem> NewItemAsync(T3Env env, decimal? price = null, bool requirePayment = false)
    {
        var catalog = env.Sp.GetRequiredService<IServiceCatalogService>();
        var category = await catalog.SaveCategoryAsync(new ServiceCategory { NameEn = "T3 Category " + Guid.NewGuid().ToString("N")[..6] });
        return await catalog.SaveItemAsync(new ServiceItem
        {
            ServiceCategoryId = category.Id,
            NameEn = "T3 Item " + Guid.NewGuid().ToString("N")[..6],
            BasePrice = price,
            RequirePaymentOnRequest = requirePayment
        });
    }

    private static Task<ServiceRequestResult> SubmitAsync(T3Env env, int itemId, string userId, string address = "House 1, Road 2", DateTime? date = null) =>
        env.Sp.GetRequiredService<IServiceRequestService>().SubmitAsync(new SubmitServiceRequest(
            itemId, userId, "Customer One", "01700000000", "customer@example.test", address, null, date, "please"));

    /// <summary>Submits, confirms (admin) and assigns a request so it sits in the Assigned state.</summary>
    private static async Task<int> AssignedRequestAsync(T3Env env, int itemId, string customer, string provider)
    {
        var requests = env.Sp.GetRequiredService<IServiceRequestService>();
        var submit = await SubmitAsync(env, itemId, customer);
        Assert.True(submit.Success, submit.Error);
        Assert.True((await requests.ConfirmAsync(submit.Request!.Id, "admin", true)).Success);
        Assert.True((await requests.AssignAsync(submit.Request.Id, provider, "admin")).Success);
        return submit.Request.Id;
    }

    // ------------------------------------------------------------------ status flow

    [Fact]
    public async Task Happy_path_runs_New_Quoted_Confirmed_Assigned_InProgress_Completed()
    {
        using var env = await T3Env.CreateAsync();
        var requests = env.Sp.GetRequiredService<IServiceRequestService>();
        var customer = await env.NewUserAsync("customer");
        var provider = await env.NewUserAsync("provider", RoleNames.ServiceProvider);
        var item = await NewItemAsync(env);

        var submit = await SubmitAsync(env, item.Id, customer);
        Assert.True(submit.Success, submit.Error);
        var id = submit.Request!.Id;
        Assert.Equal(ServiceRequestStatus.New, submit.Request.Status);
        Assert.Null(submit.Request.QuotedAmount);

        Assert.True((await requests.QuoteAsync(id, 1800m, "admin")).Success);
        Assert.Equal(ServiceRequestStatus.Quoted, (await requests.GetAsync(id))!.Status);
        Assert.True((await requests.QuoteAsync(id, 2000m, "admin")).Success);   // a quote can be revised before confirming
        Assert.Equal(2000m, (await requests.GetAsync(id))!.QuotedAmount);

        Assert.True((await requests.ConfirmAsync(id, customer, false)).Success);
        Assert.Equal(ServiceRequestStatus.Confirmed, (await requests.GetAsync(id))!.Status);

        Assert.True((await requests.AssignAsync(id, provider, "admin")).Success);
        var assigned = (await requests.GetAsync(id))!;
        Assert.Equal(ServiceRequestStatus.Assigned, assigned.Status);
        Assert.Equal(provider, assigned.AssignedProviderUserId);
        Assert.NotNull(assigned.AssignedAt);

        Assert.True((await requests.UpdateByProviderAsync(id, provider, ServiceRequestStatus.InProgress, "on my way")).Success);
        Assert.Equal(ServiceRequestStatus.InProgress, (await requests.GetAsync(id))!.Status);
        Assert.Null((await requests.GetAsync(id))!.CompletedAt);

        Assert.True((await requests.UpdateByProviderAsync(id, provider, ServiceRequestStatus.Completed, "all done")).Success);
        var done = (await requests.GetAsync(id))!;
        Assert.Equal(ServiceRequestStatus.Completed, done.Status);
        Assert.NotNull(done.CompletedAt);
        Assert.Contains("on my way", done.ProviderNotes);
        Assert.Contains("all done", done.ProviderNotes);
    }

    [Fact]
    public async Task Provider_can_complete_straight_from_Assigned_but_cannot_go_backwards_or_skip_to_other_states()
    {
        using var env = await T3Env.CreateAsync();
        var requests = env.Sp.GetRequiredService<IServiceRequestService>();
        var customer = await env.NewUserAsync("customer");
        var provider = await env.NewUserAsync("provider", RoleNames.ServiceProvider);
        var item = await NewItemAsync(env);

        var id = await AssignedRequestAsync(env, item.Id, customer, provider);

        foreach (var illegal in new[] { ServiceRequestStatus.New, ServiceRequestStatus.Quoted, ServiceRequestStatus.Confirmed,
                     ServiceRequestStatus.Assigned, ServiceRequestStatus.Cancelled, ServiceRequestStatus.Rejected })
            Assert.False((await requests.UpdateByProviderAsync(id, provider, illegal, null)).Success, illegal.ToString());

        Assert.True((await requests.UpdateByProviderAsync(id, provider, ServiceRequestStatus.InProgress, null)).Success);
        Assert.False((await requests.UpdateByProviderAsync(id, provider, ServiceRequestStatus.InProgress, null)).Success);
        Assert.True((await requests.UpdateByProviderAsync(id, provider, ServiceRequestStatus.Completed, null)).Success);
        Assert.False((await requests.UpdateByProviderAsync(id, provider, ServiceRequestStatus.InProgress, null)).Success);
        Assert.False((await requests.UpdateByProviderAsync(id, provider, ServiceRequestStatus.Completed, null)).Success);

        var second = await AssignedRequestAsync(env, item.Id, customer, provider);
        Assert.True((await requests.UpdateByProviderAsync(second, provider, ServiceRequestStatus.Completed, "quick job")).Success);
        Assert.NotNull((await requests.GetAsync(second))!.CompletedAt);
    }

    [Fact]
    public async Task Admin_transitions_are_only_allowed_from_valid_states()
    {
        using var env = await T3Env.CreateAsync();
        var requests = env.Sp.GetRequiredService<IServiceRequestService>();
        var customer = await env.NewUserAsync("customer");
        var provider = await env.NewUserAsync("provider", RoleNames.ServiceProvider);
        var item = await NewItemAsync(env);

        // New cannot be started or completed by anyone: it has no provider yet
        var fresh = (await SubmitAsync(env, item.Id, customer)).Request!.Id;
        Assert.False((await requests.UpdateByProviderAsync(fresh, provider, ServiceRequestStatus.InProgress, null)).Success);
        Assert.False((await requests.UpdateByProviderAsync(fresh, provider, ServiceRequestStatus.Completed, null)).Success);

        // reject: allowed from New / Quoted only
        Assert.True((await requests.RejectAsync(fresh, "admin", "out of area")).Success);
        Assert.Equal(ServiceRequestStatus.Rejected, (await requests.GetAsync(fresh))!.Status);
        Assert.Contains("out of area", (await requests.GetAsync(fresh))!.AdminNotes);
        Assert.False((await requests.RejectAsync(fresh, "admin", null)).Success);
        Assert.False((await requests.QuoteAsync(fresh, 100m, "admin")).Success);
        Assert.False((await requests.ConfirmAsync(fresh, "admin", true)).Success);
        Assert.False((await requests.AssignAsync(fresh, provider, "admin")).Success);
        Assert.False((await requests.CancelAsync(fresh, "admin", true, null)).Success);

        // after confirmation: no more quoting or rejecting
        var confirmed = (await SubmitAsync(env, item.Id, customer)).Request!.Id;
        Assert.True((await requests.ConfirmAsync(confirmed, "admin", true)).Success);
        Assert.False((await requests.QuoteAsync(confirmed, 100m, "admin")).Success);
        Assert.False((await requests.RejectAsync(confirmed, "admin", null)).Success);

        // quoted requests cannot be assigned before the customer (or admin) confirms
        var quoted = (await SubmitAsync(env, item.Id, customer)).Request!.Id;
        Assert.True((await requests.QuoteAsync(quoted, 500m, "admin")).Success);
        Assert.False((await requests.AssignAsync(quoted, provider, "admin")).Success);
    }

    [Fact]
    public async Task Cancel_rules_differ_for_customer_and_admin_and_notify_the_assigned_provider()
    {
        using var env = await T3Env.CreateAsync();
        var requests = env.Sp.GetRequiredService<IServiceRequestService>();
        var customer = await env.NewUserAsync("customer");
        var provider = await env.NewUserAsync("provider", RoleNames.ServiceProvider);
        var item = await NewItemAsync(env);

        var assigned = await AssignedRequestAsync(env, item.Id, customer, provider);
        Assert.True((await requests.UpdateByProviderAsync(assigned, provider, ServiceRequestStatus.InProgress, null)).Success);

        // once work started only an admin can cancel
        Assert.False((await requests.CancelAsync(assigned, customer, false, null)).Success);
        Assert.True((await requests.CancelAsync(assigned, "admin", true, "customer unreachable")).Success);
        var cancelled = (await requests.GetAsync(assigned))!;
        Assert.Equal(ServiceRequestStatus.Cancelled, cancelled.Status);
        Assert.Contains("customer unreachable", cancelled.AdminNotes);
        Assert.True(await env.Db.UserNotifications.AnyAsync(n => n.UserId == provider));

        // a cancelled request is final
        Assert.False((await requests.CancelAsync(assigned, "admin", true, null)).Success);
        Assert.False((await requests.UpdateByProviderAsync(assigned, provider, ServiceRequestStatus.Completed, null)).Success);

        // the customer can cancel while the job has not started
        var early = await AssignedRequestAsync(env, item.Id, customer, provider);
        Assert.True((await requests.CancelAsync(early, customer, false, "changed my mind")).Success);

        // completed work cannot be cancelled by anyone
        var finished = await AssignedRequestAsync(env, item.Id, customer, provider);
        Assert.True((await requests.UpdateByProviderAsync(finished, provider, ServiceRequestStatus.Completed, null)).Success);
        Assert.False((await requests.CancelAsync(finished, "admin", true, null)).Success);
        Assert.False((await requests.CancelAsync(finished, customer, false, null)).Success);
    }

    [Fact]
    public async Task Customer_confirm_needs_a_quote_and_online_payment_items_must_be_paid_first()
    {
        using var env = await T3Env.CreateAsync();
        var requests = env.Sp.GetRequiredService<IServiceRequestService>();
        var customer = await env.NewUserAsync("customer");
        var plain = await NewItemAsync(env);
        var fixedPrice = await NewItemAsync(env, 1500m, requirePayment: true);

        var unquoted = (await SubmitAsync(env, plain.Id, customer)).Request!.Id;
        Assert.False((await requests.ConfirmAsync(unquoted, customer, false)).Success);   // nothing to confirm yet

        var paid = await SubmitAsync(env, fixedPrice.Id, customer);
        Assert.Equal(ServiceRequestStatus.Quoted, paid.Request!.Status);
        Assert.Equal(1500m, paid.Request.QuotedAmount);                                    // price comes from the catalog
        Assert.False((await requests.ConfirmAsync(paid.Request.Id, customer, false)).Success);
        Assert.True((await requests.ConfirmAsync(paid.Request.Id, "admin", true)).Success); // an admin may still confirm manually
    }

    // ------------------------------------------------------------------ provider isolation

    [Fact]
    public async Task Providers_only_ever_see_and_change_requests_assigned_to_them()
    {
        using var env = await T3Env.CreateAsync();
        var requests = env.Sp.GetRequiredService<IServiceRequestService>();
        var customer = await env.NewUserAsync("customer");
        var p1 = await env.NewUserAsync("provider1", RoleNames.ServiceProvider);
        var p2 = await env.NewUserAsync("provider2", RoleNames.ServiceProvider);
        var item = await NewItemAsync(env);

        var r1 = await AssignedRequestAsync(env, item.Id, customer, p1);
        var r2 = await AssignedRequestAsync(env, item.Id, customer, p2);
        var unassigned = (await SubmitAsync(env, item.Id, customer)).Request!.Id;

        var list1 = await requests.ListForProviderAsync(p1, null);
        var list2 = await requests.ListForProviderAsync(p2, null);
        Assert.Equal(new[] { r1 }, list1.Items.Select(r => r.Id).ToArray());
        Assert.Equal(new[] { r2 }, list2.Items.Select(r => r.Id).ToArray());
        Assert.Equal(1, list1.Total);
        Assert.DoesNotContain(list1.Items.Concat(list2.Items), r => r.Id == unassigned);

        // a provider cannot touch the other provider's request, and nothing changes
        foreach (var status in new[] { ServiceRequestStatus.InProgress, ServiceRequestStatus.Completed })
            Assert.False((await requests.UpdateByProviderAsync(r2, p1, status, "hijack")).Success);
        var untouched = (await requests.GetAsync(r2))!;
        Assert.Equal(ServiceRequestStatus.Assigned, untouched.Status);
        Assert.Null(untouched.ProviderNotes);

        // unknown / blank providers see nothing and can do nothing
        Assert.Empty((await requests.ListForProviderAsync("someone-else", null)).Items);
        Assert.Empty((await requests.ListForProviderAsync("", null)).Items);
        Assert.False((await requests.UpdateByProviderAsync(r1, "", ServiceRequestStatus.InProgress, null)).Success);
        Assert.False((await requests.UpdateByProviderAsync(unassigned, p1, ServiceRequestStatus.InProgress, null)).Success);

        // status filter
        Assert.Single((await requests.ListForProviderAsync(p1, ServiceRequestStatus.Assigned)).Items);
        Assert.Empty((await requests.ListForProviderAsync(p1, ServiceRequestStatus.Completed)).Items);
    }

    [Fact]
    public async Task Reassigning_moves_the_request_and_the_previous_provider_loses_access()
    {
        using var env = await T3Env.CreateAsync();
        var requests = env.Sp.GetRequiredService<IServiceRequestService>();
        var customer = await env.NewUserAsync("customer");
        var p1 = await env.NewUserAsync("provider1", RoleNames.ServiceProvider);
        var p2 = await env.NewUserAsync("provider2", RoleNames.ServiceProvider);
        var item = await NewItemAsync(env);

        var id = await AssignedRequestAsync(env, item.Id, customer, p1);
        Assert.True((await requests.AssignAsync(id, p2, "admin")).Success);

        Assert.Empty((await requests.ListForProviderAsync(p1, null)).Items);
        Assert.Single((await requests.ListForProviderAsync(p2, null)).Items);
        Assert.False((await requests.UpdateByProviderAsync(id, p1, ServiceRequestStatus.InProgress, null)).Success);
        Assert.True((await requests.UpdateByProviderAsync(id, p2, ServiceRequestStatus.InProgress, null)).Success);

        // reassignment is not possible once the work has started
        Assert.False((await requests.AssignAsync(id, p1, "admin")).Success);
        Assert.Equal(p2, (await requests.GetAsync(id))!.AssignedProviderUserId);

        // admin search by provider returns exactly the provider's requests
        Assert.Equal(1, (await requests.SearchAsync(new ServiceRequestSearch(ProviderUserId: p2))).Total);
        Assert.Equal(0, (await requests.SearchAsync(new ServiceRequestSearch(ProviderUserId: p1))).Total);
    }

    [Fact]
    public async Task Only_active_users_in_the_provider_role_can_be_assigned_and_listed()
    {
        using var env = await T3Env.CreateAsync();
        var requests = env.Sp.GetRequiredService<IServiceRequestService>();
        var users = env.Sp.GetRequiredService<UserManager<ApplicationUser>>();
        var customer = await env.NewUserAsync("customer");
        var provider = await env.NewUserAsync("provider", RoleNames.ServiceProvider);
        var locked = await env.NewUserAsync("lockedprovider", RoleNames.ServiceProvider);
        var plainUser = await env.NewUserAsync("plain");
        var item = await NewItemAsync(env);

        var lockedUser = (await users.FindByIdAsync(locked))!;
        lockedUser.LockoutEnabled = true;
        lockedUser.LockoutEnd = DateTimeOffset.UtcNow.AddDays(1);
        Assert.True((await users.UpdateAsync(lockedUser)).Succeeded);

        var id = (await SubmitAsync(env, item.Id, customer)).Request!.Id;
        Assert.True((await requests.ConfirmAsync(id, "admin", true)).Success);

        Assert.False((await requests.AssignAsync(id, plainUser, "admin")).Success);     // not in the role
        Assert.False((await requests.AssignAsync(id, customer, "admin")).Success);      // the customer is not a provider
        Assert.False((await requests.AssignAsync(id, locked, "admin")).Success);        // locked out
        Assert.False((await requests.AssignAsync(id, "no-such-user", "admin")).Success);
        Assert.False((await requests.AssignAsync(id, "", "admin")).Success);
        Assert.Equal(ServiceRequestStatus.Confirmed, (await requests.GetAsync(id))!.Status);
        Assert.Null((await requests.GetAsync(id))!.AssignedProviderUserId);

        var options = await requests.GetProviderOptionsAsync();
        Assert.Contains(options, o => o.UserId == provider);
        Assert.DoesNotContain(options, o => o.UserId == locked);
        Assert.DoesNotContain(options, o => o.UserId == plainUser);

        Assert.True((await requests.AssignAsync(id, provider, "admin")).Success);
        Assert.Equal(1, (await requests.GetProviderOptionsAsync()).Single(o => o.UserId == provider).OpenRequests);
    }

    // ------------------------------------------------------------------ customer isolation

    [Fact]
    public async Task Customers_cannot_read_change_or_pay_other_customers_requests()
    {
        using var env = await T3Env.CreateAsync();
        var requests = env.Sp.GetRequiredService<IServiceRequestService>();
        var alice = await env.NewUserAsync("alice");
        var bob = await env.NewUserAsync("bob");
        var item = await NewItemAsync(env, 900m, requirePayment: true);

        var a = (await SubmitAsync(env, item.Id, alice)).Request!.Id;
        var b = (await SubmitAsync(env, item.Id, bob)).Request!.Id;

        Assert.Equal(new[] { a }, (await requests.ListForUserAsync(alice)).Select(r => r.Id).ToArray());
        Assert.Equal(new[] { b }, (await requests.ListForUserAsync(bob)).Select(r => r.Id).ToArray());
        Assert.Empty(await requests.ListForUserAsync("someone-else"));
        Assert.Empty(await requests.ListForUserAsync(""));

        Assert.NotNull(await requests.GetForUserAsync(a, alice));
        Assert.Null(await requests.GetForUserAsync(a, bob));
        Assert.Null(await requests.GetForUserAsync(b, alice));
        Assert.Null(await requests.GetForUserAsync(a, ""));

        Assert.False((await requests.CancelAsync(a, bob, false, "not mine")).Success);
        Assert.False((await requests.ConfirmAsync(a, bob, false)).Success);
        Assert.False((await requests.StartPaymentAsync(a, bob)).Success);
        Assert.False((await requests.StartPaymentAsync(a, "")).Success);
        Assert.Equal(ServiceRequestStatus.Quoted, (await requests.GetAsync(a))!.Status);
        Assert.Null((await requests.GetAsync(a))!.PaymentId);

        // admin search can scope by user
        Assert.Equal(1, (await requests.SearchAsync(new ServiceRequestSearch(UserId: alice))).Total);
        Assert.Equal(2, (await requests.SearchAsync(new ServiceRequestSearch())).Total);
    }

    [Fact]
    public async Task Payment_cannot_start_without_a_server_side_amount_or_after_the_request_is_closed()
    {
        using var env = await T3Env.CreateAsync();
        var requests = env.Sp.GetRequiredService<IServiceRequestService>();
        var customer = await env.NewUserAsync("customer");
        var plain = await NewItemAsync(env);
        var priced = await NewItemAsync(env, 700m, requirePayment: true);

        var noAmount = (await SubmitAsync(env, plain.Id, customer)).Request!.Id;
        Assert.False((await requests.StartPaymentAsync(noAmount, customer)).Success);

        var closed = (await SubmitAsync(env, priced.Id, customer)).Request!.Id;
        Assert.True((await requests.CancelAsync(closed, customer, false, null)).Success);
        Assert.False((await requests.StartPaymentAsync(closed, customer)).Success);

        var rejected = (await SubmitAsync(env, priced.Id, customer)).Request!.Id;
        Assert.True((await requests.RejectAsync(rejected, "admin", null)).Success);
        Assert.False((await requests.StartPaymentAsync(rejected, customer)).Success);
    }

    // ------------------------------------------------------------------ validation

    [Fact]
    public async Task Submit_validates_every_field_and_the_catalog_item()
    {
        using var env = await T3Env.CreateAsync();
        var requests = env.Sp.GetRequiredService<IServiceRequestService>();
        var catalog = env.Sp.GetRequiredService<IServiceCatalogService>();
        var customer = await env.NewUserAsync("customer");
        var item = await NewItemAsync(env);

        Task<ServiceRequestResult> Try(string name = "Customer One", string phone = "01700000000", string? email = null,
            string? address = "House 1, Road 2", DateTime? date = null, string? notes = null, int? itemId = null, string? user = null) =>
            requests.SubmitAsync(new SubmitServiceRequest(itemId ?? item.Id, user ?? customer, name, phone, email, address, null, date, notes));

        Assert.False((await Try(name: "A")).Success);
        Assert.False((await Try(name: new string('x', 201))).Success);
        Assert.False((await Try(phone: "abc")).Success);
        Assert.False((await Try(phone: "123")).Success);
        Assert.False((await Try(email: "not-an-email")).Success);
        Assert.False((await Try(address: null)).Success);
        Assert.False((await Try(address: "abc")).Success);
        Assert.False((await Try(notes: new string('n', 2001))).Success);
        Assert.False((await Try(date: DateTime.Today.AddDays(-10))).Success);
        Assert.False((await Try(date: DateTime.Today.AddYears(2))).Success);
        Assert.False((await Try(itemId: int.MaxValue)).Success);
        Assert.False((await Try(user: "no-such-user")).Success);
        Assert.Equal(0, await env.Db.ServiceRequests.CountAsync());

        // inactive items and items in inactive categories are not requestable
        var hidden = await catalog.SaveItemAsync(new ServiceItem { ServiceCategoryId = item.ServiceCategoryId, NameEn = "Hidden", IsActive = false });
        Assert.False((await Try(itemId: hidden.Id)).Success);

        var ok = await Try(date: DateTime.Today.AddDays(3), email: "customer@example.test", notes: "gate code 1234");
        Assert.True(ok.Success, ok.Error);
        Assert.Equal(ServiceRequestStatus.New, ok.Request!.Status);
        Assert.Equal(customer, ok.Request.UserId);
        Assert.StartsWith("SR-", ok.Request.ReferenceNo);
    }

    [Fact]
    public async Task Submitting_too_many_requests_in_a_short_time_is_throttled_per_customer()
    {
        using var env = await T3Env.CreateAsync();
        var spammer = await env.NewUserAsync("spammer");
        var other = await env.NewUserAsync("other");
        var item = await NewItemAsync(env);

        for (var i = 0; i < 5; i++)
            Assert.True((await SubmitAsync(env, item.Id, spammer)).Success);
        Assert.False((await SubmitAsync(env, item.Id, spammer)).Success);
        Assert.True((await SubmitAsync(env, item.Id, other)).Success);   // another customer is unaffected

        var references = await env.Db.ServiceRequests.Select(r => r.ReferenceNo).ToListAsync();
        Assert.Equal(references.Count, references.Distinct().Count());
    }

    [Fact]
    public async Task Quote_amount_is_validated_and_rounded_server_side()
    {
        using var env = await T3Env.CreateAsync();
        var requests = env.Sp.GetRequiredService<IServiceRequestService>();
        var customer = await env.NewUserAsync("customer");
        var item = await NewItemAsync(env);
        var id = (await SubmitAsync(env, item.Id, customer)).Request!.Id;

        Assert.False((await requests.QuoteAsync(id, 0m, "admin")).Success);
        Assert.False((await requests.QuoteAsync(id, -1m, "admin")).Success);
        Assert.False((await requests.QuoteAsync(id, decimal.MaxValue, "admin")).Success);
        Assert.False((await requests.QuoteAsync(int.MaxValue, 100m, "admin")).Success);
        Assert.Equal(ServiceRequestStatus.New, (await requests.GetAsync(id))!.Status);

        Assert.True((await requests.QuoteAsync(id, 123.456m, "admin")).Success);
        Assert.Equal(123.46m, (await requests.GetAsync(id))!.QuotedAmount);
    }
}
