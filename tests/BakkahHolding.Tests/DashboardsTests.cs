using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Application.Navigation;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Infrastructure.Data;
using BakkahHolding.Tests.Infrastructure;
using BakkahHolding.Web.Security;

namespace BakkahHolding.Tests;

/// <summary>Module M2: permission-driven sidebar catalog, dashboard numbers, policy and design rules.</summary>
public class DashboardMenuTests
{
    [Fact]
    public void Sidebar_hides_every_item_the_user_has_no_permission_for()
    {
        var groups = AdminMenuCatalog.For(AdminMenuCatalog.AreaAdmin, k => k == Permissions.Bookings.View);
        var items = groups.SelectMany(g => g.Items).ToList();
        var only = Assert.Single(items);
        Assert.Equal("bookings", only.Key);
        Assert.Single(groups); // groups without visible items are dropped
    }

    [Fact]
    public void Sidebar_is_empty_without_any_permission()
    {
        Assert.Empty(AdminMenuCatalog.For(AdminMenuCatalog.AreaAdmin, _ => false));
        Assert.Empty(AdminMenuCatalog.For(AdminMenuCatalog.AreaUser, _ => false));
        Assert.Empty(AdminMenuCatalog.For(AdminMenuCatalog.AreaAgent, _ => false));
    }

    [Fact]
    public void Super_admin_sees_every_admin_item_and_labels_are_bilingual()
    {
        var groups = AdminMenuCatalog.For(AdminMenuCatalog.AreaAdmin, _ => true);
        var shown = groups.SelectMany(g => g.Items).Select(i => i.Key).ToHashSet();
        var all = AdminMenuCatalog.Items.Where(i => i.Area == AdminMenuCatalog.AreaAdmin).Select(i => i.Key).ToHashSet();
        Assert.Equal(all, shown);
        Assert.All(AdminMenuCatalog.Items, i =>
        {
            Assert.False(string.IsNullOrWhiteSpace(i.LabelEn), i.Key);
            Assert.False(string.IsNullOrWhiteSpace(i.LabelBn), i.Key);
            Assert.NotEqual(i.Label("en"), i.Label("bn"));
        });
        Assert.All(groups, g => Assert.False(string.IsNullOrWhiteSpace(g.Group.Label("bn"))));
    }

    [Fact]
    public void Default_customer_role_gets_bookings_installments_rent_and_service_requests()
    {
        var granted = Permissions.DefaultRoleGrants[RoleNames.User].ToHashSet();
        var groups = AdminMenuCatalog.For(AdminMenuCatalog.AreaUser, granted.Contains);
        var urls = groups.SelectMany(g => g.Items).ToDictionary(i => i.Key, i => i.Url);

        Assert.Equal("/User/Bookings", urls["my-bookings"]);
        Assert.Equal("/User/Installments", urls["my-installments"]);
        Assert.Equal("/User/RentInvoices", urls["my-rent"]);
        Assert.Equal("/User/ServiceRequests", urls["my-service-requests"]);
        Assert.Equal("/User/Payments", urls["my-payments"]);
        Assert.Equal("/User/Leases", urls["my-lease"]);
        // service provider jobs are not part of the plain customer role
        Assert.DoesNotContain("provider-requests", urls.Keys);
    }

    [Fact]
    public void Service_provider_sees_assigned_jobs_but_not_the_admin_area()
    {
        var granted = Permissions.DefaultRoleGrants[RoleNames.ServiceProvider].ToHashSet();
        Assert.Contains("provider-requests", AdminMenuCatalog.For(AdminMenuCatalog.AreaUser, granted.Contains).SelectMany(g => g.Items).Select(i => i.Key));
        Assert.Empty(AdminMenuCatalog.For(AdminMenuCatalog.AreaAdmin, granted.Contains));
    }

    [Fact]
    public void Every_catalog_item_points_at_a_known_permission_and_group()
    {
        var groupKeys = AdminMenuCatalog.Groups.Select(g => g.Key).ToHashSet();
        Assert.All(AdminMenuCatalog.Items, i =>
        {
            Assert.True(Permissions.IsKnown(i.Permission), i.Key);
            Assert.Contains(i.Group, groupKeys);
        });
        Assert.Equal(AdminMenuCatalog.Items.Count, AdminMenuCatalog.Items.Select(i => i.Key).Distinct().Count());
    }
}

public class DashboardPolicyAndDesignTests
{
    private static readonly string[] Dashboards =
    {
        "BakkahHolding.Web.Areas.Admin.Controllers.DashboardController",
        "BakkahHolding.Web.Areas.Agent.Controllers.DashboardController",
        "BakkahHolding.Web.Areas.User.Controllers.DashboardController"
    };

    [Fact]
    public void Every_dashboard_action_is_permission_protected_and_not_role_based()
    {
        var web = typeof(HasPermissionAttribute).Assembly;
        foreach (var name in Dashboards)
        {
            var type = web.GetType(name);
            Assert.NotNull(type);
            Assert.DoesNotContain(type!.GetCustomAttributes(true), a => a is Microsoft.AspNetCore.Authorization.AuthorizeAttribute { Roles: not null });
            var classGuard = type.GetCustomAttributes(true).Any(a => a is HasPermissionAttribute);
            foreach (var m in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                         .Where(m => typeof(IActionResult).IsAssignableFrom(m.ReturnType) ||
                                     (m.ReturnType.IsGenericType && typeof(IActionResult).IsAssignableFrom(m.ReturnType.GetGenericArguments()[0]))))
            {
                var guarded = classGuard || m.GetCustomAttributes(true).Any(a => a is HasPermissionAttribute);
                Assert.True(guarded, $"{type.Name}.{m.Name} has no [HasPermission]");
            }
        }
    }

    [Fact]
    public void Every_post_action_of_the_user_dashboard_validates_the_antiforgery_token()
    {
        var type = typeof(HasPermissionAttribute).Assembly.GetType("BakkahHolding.Web.Areas.User.Controllers.DashboardController")!;
        foreach (var m in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                     .Where(m => m.GetCustomAttributes<HttpPostAttribute>().Any()))
            Assert.True(m.GetCustomAttributes<ValidateAntiForgeryTokenAttribute>().Any(), m.Name);
    }

    [Fact]
    public void Dashboard_layout_files_use_tokens_only_and_old_assets_are_gone()
    {
        Assert.False(File.Exists(TestPaths.WebProject("wwwroot", "css", "admin.css")));
        Assert.False(File.Exists(TestPaths.WebProject("wwwroot", "css", "user.css")));
        Assert.False(File.Exists(TestPaths.WebProject("Areas", "Agent", "Views", "Shared", "_Layout.cshtml")));

        var hex = new Regex(@"#[0-9a-fA-F]{6}\b|#[0-9a-fA-F]{3}\b(?![\w-])");
        string[] files =
        {
            TestPaths.WebProject("wwwroot", "css", "modules", "dashboards.css"),
            TestPaths.WebProject("Views", "Shared", "_DashboardLayout.cshtml"),
            TestPaths.WebProject("Views", "Shared", "_DashboardSidebar.cshtml"),
            TestPaths.WebProject("Views", "Shared", "_DashStatCard.cshtml"),
            TestPaths.WebProject("Areas", "Admin", "Views", "Dashboard", "Index.cshtml"),
            TestPaths.WebProject("Areas", "Agent", "Views", "Dashboard", "Index.cshtml"),
            TestPaths.WebProject("Areas", "User", "Views", "Dashboard", "Index.cshtml")
        };
        foreach (var f in files)
        {
            var text = File.ReadAllText(f);
            // ignore '#dashMain' style fragment links: only hex-looking colours that are not anchors
            var colours = hex.Matches(text).Select(m => m.Value).Where(v => !text.Contains("href=\"" + v) && !text.Contains("data-bs-target=\"" + v)).ToList();
            Assert.True(colours.Count == 0, $"{Path.GetFileName(f)} contains hardcoded colours: {string.Join(", ", colours)}");
        }
    }

    [Fact]
    public void Dashboard_layout_loads_the_design_system_and_no_bootstrap_css()
    {
        var layout = File.ReadAllText(TestPaths.WebProject("Views", "Shared", "_DashboardLayout.cshtml"));
        Assert.Contains("css/bakkah.css", layout);
        Assert.Contains("css/modules/dashboards.css", layout);
        Assert.Contains("ThemeStyle", layout);
        Assert.Contains("data-theme-toggle", layout);
        Assert.Contains("data-lang-switch", layout);
        Assert.DoesNotContain("bootstrap.min.css", layout);
        Assert.DoesNotContain("<script>", layout); // inline scripts would need a CSP nonce
    }

    [Fact]
    public void Dashboards_translations_have_the_same_keys_in_english_and_bangla()
    {
        static Dictionary<string, string> Load(string lang) =>
            JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(TestPaths.WebProject("Resources", "i18n", lang, "dashboards.json")))!;
        var en = Load("en");
        var bn = Load("bn");
        Assert.NotEmpty(en);
        Assert.Equal(en.Keys.OrderBy(k => k), bn.Keys.OrderBy(k => k));
        Assert.All(en.Keys, k => Assert.StartsWith("dashboards.", k));
        Assert.All(bn, kv => Assert.False(string.IsNullOrWhiteSpace(kv.Value), kv.Key));
    }

    [Fact]
    public void Every_dashboards_key_used_in_views_exists_in_the_translations()
    {
        var en = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(TestPaths.WebProject("Resources", "i18n", "en", "dashboards.json")))!;
        var key = new Regex("\"(dashboards\\.[A-Za-z0-9.]+)\"");
        var used = new HashSet<string>();
        foreach (var dir in new[] { TestPaths.WebProject("Views", "Shared"), TestPaths.WebProject("Areas") })
            foreach (var f in Directory.EnumerateFiles(dir, "*.cs*", SearchOption.AllDirectories))
                foreach (Match m in key.Matches(File.ReadAllText(f))) used.Add(m.Groups[1].Value);
        Assert.NotEmpty(used);
        Assert.Empty(used.Where(k => !en.ContainsKey(k)));
    }
}

public class DashboardStatsTests
{
    private static async Task<(BakkahWebFactory Factory, IServiceScope Scope, ApplicationDbContext Db, IDashboardStatsService Stats)> StartAsync()
    {
        var factory = new BakkahWebFactory();
        await factory.SeedAsync();
        var scope = factory.Services.CreateScope();
        return (factory, scope, scope.ServiceProvider.GetRequiredService<ApplicationDbContext>(), scope.ServiceProvider.GetRequiredService<IDashboardStatsService>());
    }

    private static Booking NewBooking(string userId, BookingStatus status, string refNo) => new()
    {
        ReferenceNo = refNo, UserId = userId, Status = status, PropertyId = 1, TotalPrice = 1_000_000m, Currency = "BDT"
    };

    [Fact]
    public async Task Customer_numbers_only_count_the_signed_in_users_own_records()
    {
        var (factory, scope, db, stats) = await StartAsync();
        using var _f = factory; using var _s = scope;
        var today = DateTime.UtcNow.Date;

        var bookingA = NewBooking("user-a", BookingStatus.DepositPaid, "BK-A1");
        var bookingA2 = NewBooking("user-a", BookingStatus.Cancelled, "BK-A2");
        var bookingB = NewBooking("user-b", BookingStatus.DepositPaid, "BK-B1");
        db.Bookings.AddRange(bookingA, bookingA2, bookingB);

        var planA = new InstallmentPlan { Booking = bookingA, TotalAmount = 900_000m, Status = InstallmentPlanStatus.Active, TenureMonths = 6, StartDate = today.AddMonths(-1) };
        var planB = new InstallmentPlan { Booking = bookingB, TotalAmount = 900_000m, Status = InstallmentPlanStatus.Active, TenureMonths = 6, StartDate = today.AddMonths(-1) };
        db.Installments.AddRange(
            new Installment { Plan = planA, Number = 1, DueDate = today.AddDays(-3), Amount = 100m, Status = InstallmentStatus.Pending },
            new Installment { Plan = planA, Number = 2, DueDate = today.AddDays(20), Amount = 100m, Status = InstallmentStatus.Pending },
            new Installment { Plan = planA, Number = 3, DueDate = today.AddDays(50), Amount = 100m, PaidAmount = 100m, Status = InstallmentStatus.Paid },
            new Installment { Plan = planB, Number = 1, DueDate = today.AddDays(-9), Amount = 777m, Status = InstallmentStatus.Overdue });

        var leaseA = new Lease { PropertyId = 1, TenantUserId = "user-a", StartDate = today.AddMonths(-2), MonthlyRent = 25_000m, Status = LeaseStatus.Active };
        var leaseB = new Lease { PropertyId = 2, TenantUserId = "user-b", StartDate = today.AddMonths(-2), MonthlyRent = 99_000m, Status = LeaseStatus.Active };
        db.RentInvoices.AddRange(
            new RentInvoice { InvoiceNo = "INV-A1", Lease = leaseA, PeriodStart = today.AddDays(-30), PeriodEnd = today, DueDate = today.AddDays(5), Amount = 25_000m, Status = RentInvoiceStatus.Unpaid },
            new RentInvoice { InvoiceNo = "INV-A0", Lease = leaseA, PeriodStart = today.AddDays(-60), PeriodEnd = today.AddDays(-31), DueDate = today.AddDays(-25), Amount = 25_000m, PaidAmount = 25_000m, Status = RentInvoiceStatus.Paid },
            new RentInvoice { InvoiceNo = "INV-B1", Lease = leaseB, PeriodStart = today.AddDays(-30), PeriodEnd = today, DueDate = today.AddDays(5), Amount = 99_000m, Status = RentInvoiceStatus.Unpaid });

        db.ServiceRequests.AddRange(
            new ServiceRequest { ReferenceNo = "SR-A1", UserId = "user-a", ServiceItemId = 1, Status = ServiceRequestStatus.Quoted, ContactName = "A", ContactPhone = "1" },
            new ServiceRequest { ReferenceNo = "SR-A2", UserId = "user-a", ServiceItemId = 1, Status = ServiceRequestStatus.Completed, ContactName = "A", ContactPhone = "1" },
            new ServiceRequest { ReferenceNo = "SR-B1", UserId = "user-b", ServiceItemId = 1, Status = ServiceRequestStatus.New, ContactName = "B", ContactPhone = "2", AssignedProviderUserId = "user-a" });
        db.Payments.AddRange(
            new Payment { TranId = "T-A1", UserId = "user-a", Amount = 100m, Status = PaymentStatus.Paid, PaidAt = DateTime.UtcNow },
            new Payment { TranId = "T-A2", UserId = "user-a", Amount = 100m, Status = PaymentStatus.Pending },
            new Payment { TranId = "T-B1", UserId = "user-b", Amount = 100m, Status = PaymentStatus.Paid, PaidAt = DateTime.UtcNow });
        await db.SaveChangesAsync();

        var a = await stats.GetCustomerCommerceAsync("user-a");
        Assert.Equal(1, a.ActiveBookings);
        Assert.Equal(2, a.OutstandingInstallments);
        Assert.Equal(1, a.OverdueInstallments);
        Assert.Equal(today.AddDays(-3), a.NextInstallmentDue);
        Assert.Equal(100m, a.NextInstallmentAmount);
        Assert.Equal(1, a.UnpaidRentInvoices);
        Assert.Equal(25_000m, a.RentOutstanding);
        Assert.Equal(1, a.OpenServiceRequests);
        Assert.Equal(1, a.AwaitingPaymentServiceRequests);
        Assert.Equal(0, a.AssignedJobs);
        Assert.Equal(1, a.PaidPayments);

        var b = await stats.GetCustomerCommerceAsync("user-b");
        Assert.Equal(1, b.ActiveBookings);
        Assert.Equal(777m, b.NextInstallmentAmount);
        Assert.Equal(99_000m, b.RentOutstanding);
        Assert.Equal(1, b.OpenServiceRequests);

        var provider = await stats.GetCustomerCommerceAsync("user-a");
        Assert.Equal(0, provider.AssignedJobs); // SR-B1 is still New, not yet assigned
        db.ServiceRequests.Single(s => s.ReferenceNo == "SR-B1").Status = ServiceRequestStatus.Assigned;
        await db.SaveChangesAsync();
        Assert.Equal(1, (await stats.GetCustomerCommerceAsync("user-a")).AssignedJobs);

        var nobody = await stats.GetCustomerCommerceAsync("someone-else");
        Assert.Equal(0, nobody.ActiveBookings + nobody.OutstandingInstallments + nobody.UnpaidRentInvoices + nobody.OpenServiceRequests + nobody.PaidPayments);
        Assert.Equal(0, (await stats.GetCustomerCommerceAsync("")).ActiveBookings);
    }

    [Fact]
    public async Task Admin_numbers_cover_every_pending_work_queue_and_the_revenue_series()
    {
        var (factory, scope, db, stats) = await StartAsync();
        using var _f = factory; using var _s = scope;
        var today = DateTime.UtcNow.Date;

        var pending = NewBooking("u1", BookingStatus.Pending, "BK-1");
        var paid = NewBooking("u2", BookingStatus.Paid, "BK-2");
        db.Bookings.AddRange(pending, paid);
        var plan = new InstallmentPlan { Booking = paid, Status = InstallmentPlanStatus.Active, TenureMonths = 3, StartDate = today.AddMonths(-3) };
        db.Installments.Add(new Installment { Plan = plan, Number = 1, DueDate = today.AddDays(-2), Amount = 10m, Status = InstallmentStatus.Pending });
        db.Leases.Add(new Lease { PropertyId = 1, TenantUserId = "u3", StartDate = today, MonthlyRent = 1m, Status = LeaseStatus.Active });
        db.ServiceRequests.Add(new ServiceRequest { ReferenceNo = "SR-1", UserId = "u1", ServiceItemId = 1, Status = ServiceRequestStatus.New, ContactName = "n", ContactPhone = "1" });
        db.BankTransferRecords.Add(new BankTransferRecord { UserId = "u1", Amount = 500m, Status = BankTransferStatus.Submitted });
        db.Payments.AddRange(
            new Payment { TranId = "P-1", Amount = 5_000m, Status = PaymentStatus.Paid, PaidAt = DateTime.UtcNow },
            new Payment { TranId = "P-2", Amount = 700m, Status = PaymentStatus.Pending },
            new Payment { TranId = "P-3", Amount = 900m, Status = PaymentStatus.Review });
        await db.SaveChangesAsync();

        var s = await stats.GetAdminCommerceAsync(14);
        Assert.Equal(1, s.PendingBookings);
        Assert.Equal(1, s.ActiveBookings);
        Assert.Equal(1, s.ActiveLeases);
        Assert.Equal(1, s.OverdueInstallments);
        Assert.Equal(1, s.PendingBankTransfers);
        Assert.Equal(1, s.PaymentsInReview);
        Assert.Equal(1, s.NewServiceRequests);
        Assert.Equal(1, s.OpenServiceRequests);
        Assert.Equal(5_000m, s.PaidLast30Days);
        Assert.Equal(700m, s.PendingPaymentsTotal);
        Assert.Equal(14, s.Revenue.Count);
        Assert.Equal(today, s.Revenue[^1].Day);
        Assert.Equal(5_000m, s.Revenue[^1].Amount);
        Assert.Equal(0m, s.Revenue[0].Amount);

        var badges = await stats.GetMenuBadgesAsync();
        Assert.Equal(1, badges["bank-transfers"]);
        Assert.Equal(1, badges["service-requests"]);
        Assert.Equal(1, badges["payments"]);
        Assert.Equal(1, badges["installments"]);

        // days is clamped
        Assert.Equal(90, (await stats.GetAdminCommerceAsync(1000)).Revenue.Count);
        Assert.Single((await stats.GetAdminCommerceAsync(0)).Revenue);
    }
}
