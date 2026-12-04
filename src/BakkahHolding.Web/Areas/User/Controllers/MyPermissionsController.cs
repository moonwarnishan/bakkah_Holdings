using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Web.Security;

namespace BakkahHolding.Web.Areas.User.Controllers;

/// <summary>
/// "My permissions" (module M4): shows the signed-in user which roles they hold and what each permission allows.
/// It only ever reads the caller's own data (the id comes from the sign-in cookie, never from the request).
/// </summary>
[Area(AppConstants.Areas.User)]
[HasPermission(Permissions.Customer.Profile)]
public class MyPermissionsController : Controller
{
    private readonly IRoleAdministrationService _roleAdmin;

    public MyPermissionsController(IRoleAdministrationService roleAdmin) => _roleAdmin = roleAdmin;

    public async Task<IActionResult> Index()
    {
        var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrEmpty(userId)) return Challenge();

        var effective = await _roleAdmin.GetEffectivePermissionsAsync(userId);
        return View(effective);
    }
}
