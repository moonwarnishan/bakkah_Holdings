using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using BakkahHolding.Infrastructure.Data;

namespace BakkahHolding.Web.Filters;

public class RequireEmailVerifiedAttribute : TypeFilterAttribute
{
    public RequireEmailVerifiedAttribute() : base(typeof(RequireEmailVerifiedFilter)) { }
}

public class RequireEmailVerifiedFilter : IAsyncActionFilter
{
    private readonly UserManager<ApplicationUser> _userManager;

    public RequireEmailVerifiedFilter(UserManager<ApplicationUser> userManager)
    {
        _userManager = userManager;
    }

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var user = await _userManager.GetUserAsync(context.HttpContext.User);

        if (user != null && !user.EmailConfirmed)
        {
            var controller = context.Controller as Controller;
            if (controller != null)
            {
                controller.TempData["VerifyEmailRequired"] = "flash.verify.email.required";
            }
            context.Result = new RedirectToActionResult("Index", "Dashboard", new { area = "User" });
            return;
        }

        await next();
    }
}
