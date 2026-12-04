using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Domain.Constants;

namespace BakkahHolding.Web.Security;

/// <summary>
/// Protects a controller or action with one or more permission keys (any-of when several are listed).
/// Several attributes stack with AND semantics. Anonymous users are redirected to login; signed-in users
/// without the permission get the branded 403 page (/access-denied), never a 404.
/// <code>[HasPermission(Permissions.Properties.View)]</code>
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true, Inherited = true)]
public sealed class HasPermissionAttribute : AuthorizeAttribute
{
    public const string PolicyPrefix = "perm:";

    public HasPermissionAttribute(params string[] permissions)
    {
        if (permissions == null || permissions.Length == 0)
            throw new ArgumentException("At least one permission key is required.", nameof(permissions));
        Permissions = permissions;
        Policy = PolicyPrefix + string.Join("|", permissions);
    }

    public string[] Permissions { get; }
}

public sealed class PermissionRequirement : IAuthorizationRequirement
{
    public PermissionRequirement(string permission) => Permission = permission;
    /// <summary>One key, or several keys separated by '|' (any-of).</summary>
    public string Permission { get; }
}

/// <summary>Builds "perm:xxx" policies on demand so there is no policy registration per permission.</summary>
public sealed class PermissionPolicyProvider : DefaultAuthorizationPolicyProvider
{
    public PermissionPolicyProvider(IOptions<AuthorizationOptions> options) : base(options) { }

    public override async Task<AuthorizationPolicy?> GetPolicyAsync(string policyName)
    {
        if (policyName.StartsWith(HasPermissionAttribute.PolicyPrefix, StringComparison.Ordinal))
        {
            var permission = policyName[HasPermissionAttribute.PolicyPrefix.Length..];
            return new AuthorizationPolicyBuilder()
                .RequireAuthenticatedUser()
                .AddRequirements(new PermissionRequirement(permission))
                .Build();
        }
        return await base.GetPolicyAsync(policyName);
    }
}

public sealed class PermissionHandler : AuthorizationHandler<PermissionRequirement>
{
    private readonly IPermissionService _permissions;

    public PermissionHandler(IPermissionService permissions) => _permissions = permissions;

    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, PermissionRequirement requirement)
    {
        if (await _permissions.HasPermissionAsync(context.User, requirement.Permission))
        {
            context.Succeed(requirement);
        }
    }
}

/// <summary>Synchronous permission check for views and tag helpers (backed by the per-request preloaded set).</summary>
public interface IViewPermission
{
    bool Can(string permission);
}

public sealed class ViewPermission : IViewPermission
{
    private readonly IHttpContextAccessor _http;
    private readonly IPermissionService _permissions;

    public ViewPermission(IHttpContextAccessor http, IPermissionService permissions)
    {
        _http = http;
        _permissions = permissions;
    }

    public bool Can(string permission)
    {
        var user = _http.HttpContext?.User;
        return user != null && _permissions.Has(user, permission);
    }
}
