using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Infrastructure.Data;
using BakkahHolding.Web.Security;

namespace BakkahHolding.Web.Areas.Agent.Controllers;

[Area(AppConstants.Areas.Agent)]
[HasPermission(Permissions.Agent.Dashboard)]
public class DashboardController : Controller
{
    private readonly IAgentDashboardService _agentDashboardService;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly ILogger<DashboardController> _logger;

    public DashboardController(
        IAgentDashboardService agentDashboardService,
        UserManager<ApplicationUser> userManager,
        ILogger<DashboardController> logger)
    {
        _agentDashboardService = agentDashboardService;
        _userManager = userManager;
        _logger = logger;
    }

    [HttpGet]
    public async Task<IActionResult> Index()
    {
        var user = await _userManager.GetUserAsync(User);
        if (user == null)
        {
            return RedirectToAction("Index", "Home", new { area = "" });
        }

        var (agent, wasCreated) = await _agentDashboardService.GetOrCreateAgentProfileAsync(
            user.FirstName, user.LastName, user.Email, user.PhoneNumber);

        if (wasCreated)
        {
            _logger.LogInformation("Creating agent profile for user {UserId} with email {Email}", user.Id, user.Email);

            user.AgentProfileId = agent.Id;
            await _userManager.UpdateAsync(user);

            _logger.LogInformation("Agent profile created with ID {AgentId} for user {UserId}", agent.Id, user.Id);
        }

        var stats = await _agentDashboardService.GetDashboardStatsAsync(agent.Id);

        var model = new AgentDashboardViewModel
        {
            Agent = agent,
            TotalProperties = stats.TotalProperties,
            ActiveProperties = stats.ActiveProperties,
            FeaturedProperties = stats.FeaturedProperties,
            TotalInquiries = stats.TotalInquiries,
            UnreadInquiries = stats.UnreadInquiries,
            RecentProperties = stats.RecentProperties,
            RecentInquiries = stats.RecentInquiries
        };

        return View(model);
    }
}

public class AgentDashboardViewModel
{
    public BakkahHolding.Domain.Entities.Agent? Agent { get; set; }
    public int TotalProperties { get; set; }
    public int ActiveProperties { get; set; }
    public int FeaturedProperties { get; set; }
    public int TotalInquiries { get; set; }
    public int UnreadInquiries { get; set; }
    public List<BakkahHolding.Domain.Entities.Property> RecentProperties { get; set; } = new();
    public List<BakkahHolding.Domain.Entities.Contact> RecentInquiries { get; set; } = new();
}
