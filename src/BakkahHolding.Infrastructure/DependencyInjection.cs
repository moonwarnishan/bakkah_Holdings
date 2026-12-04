using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Infrastructure.Data;
using BakkahHolding.Infrastructure.Repositories;
using BakkahHolding.Infrastructure.Modules;

namespace BakkahHolding.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructureServices(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("DefaultConnection");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            // Fail fast with an actionable message instead of a NullReferenceException deep inside EF Core.
            throw new InvalidOperationException(
                "Connection string 'ConnectionStrings:DefaultConnection' is missing or empty. " +
                "Set it in appsettings.json or via the ConnectionStrings__DefaultConnection environment variable.");
        }

        // Audit trail: who is acting (read per request from HttpContext) and the interceptor that
        // turns every SaveChanges into AuditLog rows. Both are stateless per request -> singletons.
        services.AddHttpContextAccessor();
        services.AddSingleton<ICurrentUserService, Services.CurrentUserService>();
        services.AddSingleton<Auditing.AuditSaveChangesInterceptor>();
        services.AddScoped<IAuditLogService, Services.AuditLogService>();

        services.AddDbContext<ApplicationDbContext>((sp, options) =>
            options.AddInterceptors(sp.GetRequiredService<Auditing.AuditSaveChangesInterceptor>())
            // Money/booking entities reference soft-deletable Property by design (a property with bookings must not be deleted).
            .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.CoreEventId.PossibleIncorrectRequiredNavigationWithQueryFilterInteractionWarning))
            .UseSqlServer(
                connectionString,
                sql =>
                {
                    sql.MigrationsAssembly(typeof(ApplicationDbContext).Assembly.FullName);

                    // Shared SQL Server hosts drop connections and time out under load. Retry the
                    // well-known transient error numbers (deadlocks, timeouts, connection resets)
                    // instead of surfacing them as HTTP 500s.
                    // NOTE: with a retrying execution strategy, any user-initiated transaction must be
                    // wrapped in Database.CreateExecutionStrategy().ExecuteAsync(...) - see the
                    // property Create/Edit actions.
                    sql.EnableRetryOnFailure(
                        maxRetryCount: 5,
                        maxRetryDelay: TimeSpan.FromSeconds(10),
                        errorNumbersToAdd: null);

                    sql.CommandTimeout(60);
                }));

        services.AddScoped<IUnitOfWork, UnitOfWork>();

        // Lives here rather than Application/DependencyInjection.cs: the implementation
        // needs UserManager<ApplicationUser>/RoleManager<IdentityRole>, and ApplicationUser
        // is defined in Infrastructure.Data - Application can't reference it without a
        // circular project dependency, so only the interface lives in Application.
        services.AddScoped<IUserManagementService, Services.UserManagementService>();
        services.AddScoped<IAgentRoleLookup, Services.AgentRoleLookup>();
        services.AddScoped<IPropertyStatusGuard, Services.PropertyStatusGuard>();

        // Permission system (Identity role claims of type "permission")
        services.AddScoped<IPermissionService, Services.PermissionService>();
        services.AddScoped<IRolePermissionService, Services.RolePermissionService>();

        // Module agents register their own services in DependencyInjection.Modules/<Module>Module.cs
        services.AddInfrastructureModules(configuration);

        return services;
    }
}
