using Microsoft.AspNetCore.Mvc.Filters;

namespace BakkahHolding.Web.Filters;

/// <summary>
/// Normalises paging arguments on every action before it runs.
///
/// Dozens of list actions take <c>int page = 1</c> (and some <c>int pageSize</c>) and feed them
/// straight into <c>Skip((page - 1) * pageSize)</c>. A query string such as <c>?page=0</c>,
/// <c>?page=-3</c> or <c>?page=abc</c> binds as 0 and produced a negative OFFSET, which SQL Server
/// rejects - an HTTP 500 on a public URL that bots hit constantly. Guarding here fixes every
/// action at once instead of patching each service individually.
/// </summary>
public sealed class PagingGuardFilter : IActionFilter
{
    private const int MaxPageSize = 100;

    public void OnActionExecuting(ActionExecutingContext context)
    {
        foreach (var key in context.ActionArguments.Keys.ToList())
        {
            if (string.Equals(key, "page", StringComparison.OrdinalIgnoreCase)
                && context.ActionArguments[key] is int page && page < 1)
            {
                context.ActionArguments[key] = 1;
            }
            else if (string.Equals(key, "pageSize", StringComparison.OrdinalIgnoreCase)
                     && context.ActionArguments[key] is int pageSize)
            {
                if (pageSize < 1) context.ActionArguments[key] = 12;
                else if (pageSize > MaxPageSize) context.ActionArguments[key] = MaxPageSize;
            }
        }

        // Paging values that arrived malformed should not leave the model state invalid either.
        if (context.ModelState.TryGetValue("page", out var pageState) && pageState.Errors.Count > 0)
        {
            context.ModelState.Remove("page");
        }
    }

    public void OnActionExecuted(ActionExecutedContext context)
    {
    }
}
