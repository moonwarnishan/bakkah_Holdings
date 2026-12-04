using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Infrastructure.Data;
using BakkahHolding.Web.Security;

namespace BakkahHolding.Web.Areas.Admin.Controllers;

[Area("Admin")]
[HasPermission(Permissions.Dashboard.View)]
public class DashboardController : Controller
{
    private readonly IAdminDashboardService _dashboardService;
    private readonly IDashboardStatsService _statsService;
    private readonly IViewPermission _permission;
    private readonly UserManager<ApplicationUser> _userManager;

    public DashboardController(
        IAdminDashboardService dashboardService,
        IDashboardStatsService statsService,
        IViewPermission permission,
        UserManager<ApplicationUser> userManager)
    {
        _dashboardService = dashboardService;
        _statsService = statsService;
        _permission = permission;
        _userManager = userManager;
    }

    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var stats = await _dashboardService.GetDashboardStatsAsync();
        // Contact rows are the same people as leads: a lead viewer sees them through the scoped lead screens only, never as an
        // unscoped dashboard panel or counter.
        var showContacts = _permission.Can(Permissions.Contacts.View) && !(_permission.Can(Permissions.Leads.ViewOwn)
            || _permission.Can(Permissions.Leads.ViewTeam) || _permission.Can(Permissions.Leads.ViewAll));

        var model = new AdminDashboardViewModel
        {
            TotalProperties = stats.TotalProperties,
            ActiveProperties = stats.ActiveProperties,
            FeaturedProperties = stats.FeaturedProperties,
            TotalAgents = stats.TotalAgents,
            ShowContacts = showContacts,
            TotalContacts = showContacts ? stats.TotalContacts : 0,
            UnreadContacts = showContacts ? stats.UnreadContacts : 0,
            TotalBlogs = stats.TotalBlogs,
            PublishedBlogs = stats.PublishedBlogs,
            TotalUsers = _permission.Can(Permissions.Users.View) ? await _userManager.Users.CountAsync(ct) : 0,
            TotalNewsletterSubscribers = stats.TotalNewsletterSubscribers,
            TotalProjects = stats.TotalProjects,
            TotalTestimonials = stats.TotalTestimonials,
            RecentProperties = _permission.Can(Permissions.Properties.View) ? stats.RecentProperties : new(),
            RecentContacts = showContacts ? stats.RecentContacts : new()
        };

        // Commerce numbers are only loaded when the user may see at least one commerce screen.
        if (_permission.Can(Permissions.Bookings.View) || _permission.Can(Permissions.Payments.View) ||
            _permission.Can(Permissions.Payments.BankTransfers) || _permission.Can(Permissions.Services.Requests) ||
            _permission.Can(Permissions.Installments.View) || _permission.Can(Permissions.Leases.View) ||
            _permission.Can(Permissions.Rent.Invoices))
        {
            model.Commerce = await _statsService.GetAdminCommerceAsync(14, ct);
        }

        return View(model);
    }
}

public class AdminDashboardViewModel
{
    public int TotalProperties { get; set; }
    public int ActiveProperties { get; set; }
    public int FeaturedProperties { get; set; }
    public int TotalAgents { get; set; }
    public bool ShowContacts { get; set; }
    public int TotalContacts { get; set; }
    public int UnreadContacts { get; set; }
    public int TotalBlogs { get; set; }
    public int PublishedBlogs { get; set; }
    public int TotalUsers { get; set; }
    public int TotalNewsletterSubscribers { get; set; }
    public int TotalProjects { get; set; }
    public int TotalTestimonials { get; set; }
    public List<BakkahHolding.Domain.Entities.Property> RecentProperties { get; set; } = new();
    public List<BakkahHolding.Domain.Entities.Contact> RecentContacts { get; set; } = new();

    /// <summary>Null when the user holds no commerce permission.</summary>
    public AdminCommerceStats? Commerce { get; set; }
}
