using System.Reflection;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using BakkahHolding.Application.Interfaces;
using BakkahHolding.Application.Services.Leads;
using BakkahHolding.Domain.Constants;
using BakkahHolding.Domain.Entities;
using BakkahHolding.Domain.Enums;
using BakkahHolding.Infrastructure.Data;
using BakkahHolding.Tests.Infrastructure;

namespace BakkahHolding.Tests;

/// <summary>
/// LT2 shared helpers: a seeded world (EF InMemory, real services), runtime-created roles and users, lead factories and a small
/// DispatchProxy used to fake wide service interfaces (booking, lease, service request, pipeline) without writing every member.
/// </summary>
internal sealed class LT2World : IDisposable
{
    private readonly BakkahWebFactory? _ownedFactory;
    private int _n;

    public IServiceScope Scope { get; }
    public IServiceProvider Sp => Scope.ServiceProvider;
    public ApplicationDbContext Db => Sp.GetRequiredService<ApplicationDbContext>();
    public Dictionary<string, string> RoleOf { get; } = new();

    public int SourceId { get; private set; }
    public int PhoneSourceId { get; private set; }
    public int WalkInSourceId { get; private set; }
    public int NewStageId { get; private set; }
    public int ContactedStageId { get; private set; }
    public int WonStageId { get; private set; }
    public int LostStageId { get; private set; }

    private LT2World(IServiceScope scope, BakkahWebFactory? ownedFactory)
    {
        Scope = scope;
        _ownedFactory = ownedFactory;
    }

    /// <summary>Own factory with the production seed.</summary>
    public static async Task<LT2World> StartAsync()
    {
        var factory = new BakkahWebFactory();
        await factory.SeedAsync();
        var world = new LT2World(factory.Services.CreateScope(), factory);
        await world.LoadLookupsAsync();
        return world;
    }

    /// <summary>Over an already seeded host (HTTP tests).</summary>
    public static async Task<LT2World> OverAsync(IServiceProvider root)
    {
        var world = new LT2World(root.CreateScope(), null);
        await world.LoadLookupsAsync();
        return world;
    }

    private async Task LoadLookupsAsync()
    {
        var db = Db;
        var stages = await db.LeadStages.AsNoTracking().ToListAsync();
        var sources = await db.LeadSources.AsNoTracking().ToListAsync();
        NewStageId = stages.First(s => s.IsDefault).Id;
        ContactedStageId = stages.First(s => s.Code == LeadStageCodes.Contacted).Id;
        WonStageId = stages.First(s => s.Type == LeadStageType.Won).Id;
        LostStageId = stages.First(s => s.Type == LeadStageType.Lost).Id;
        SourceId = sources.First(s => s.Code == LeadSourceCodes.Manual).Id;
        PhoneSourceId = sources.First(s => s.Code == LeadSourceCodes.Phone).Id;
        WalkInSourceId = sources.First(s => s.Code == LeadSourceCodes.WalkIn).Id;
    }

    // ------------------------------------------------------------------------------------------ users and roles

    public Task<string> UserAsync(string label, params string[] keys) => CreateUserAsync(label, true, true, keys);

    public Task<string> InactiveUserAsync(string label, params string[] keys) => CreateUserAsync(label, false, true, keys);

    private async Task<string> CreateUserAsync(string label, bool active, bool emailConfirmed, string[] keys)
    {
        var roleName = "LT2 " + label + " " + Guid.NewGuid().ToString("N")[..8];
        var created = await Sp.GetRequiredService<IRolePermissionService>().CreateRoleAsync(roleName, keys);
        Assert.True(created.Success, created.Error);

        var um = Sp.GetRequiredService<UserManager<ApplicationUser>>();
        var email = $"lt2-{Guid.NewGuid():N}@example.test";
        var user = new ApplicationUser
        {
            UserName = email, Email = email, FirstName = "LT2", LastName = label, EmailConfirmed = emailConfirmed, IsActive = active
        };
        var result = await um.CreateAsync(user, "Test-Pass-123!");
        Assert.True(result.Succeeded, string.Join(", ", result.Errors.Select(e => e.Description)));
        Assert.True((await um.AddToRoleAsync(user, roleName)).Succeeded);

        RoleOf[user.Id] = roleName;
        Sp.GetRequiredService<IPermissionService>().InvalidateAll();
        return user.Id;
    }

    public async Task<string> SuperAdminAsync()
    {
        var um = Sp.GetRequiredService<UserManager<ApplicationUser>>();
        var email = $"lt2-super-{Guid.NewGuid():N}@example.test";
        var user = new ApplicationUser { UserName = email, Email = email, FirstName = "LT2", LastName = "Super", EmailConfirmed = true, IsActive = true };
        Assert.True((await um.CreateAsync(user, "Test-Pass-123!")).Succeeded);
        Assert.True((await um.AddToRoleAsync(user, RoleNames.SuperAdmin)).Succeeded);
        Sp.GetRequiredService<IPermissionService>().InvalidateAll();
        return user.Id;
    }

    /// <summary>Plain customer account (no staff role), e.g. as a conversion target.</summary>
    public async Task<ApplicationUser> CustomerAsync(string email, bool confirmed, bool active = true)
    {
        var um = Sp.GetRequiredService<UserManager<ApplicationUser>>();
        var user = new ApplicationUser { UserName = email, Email = email, FirstName = "Cust", LastName = "Omer", EmailConfirmed = confirmed, IsActive = active };
        Assert.True((await um.CreateAsync(user, "Test-Pass-123!")).Succeeded);
        return user;
    }

    public Task<LeadScope> ScopeAsync(string userId) => Sp.GetRequiredService<ILeadVisibility>().GetScopeAsync(userId);

    // ------------------------------------------------------------------------------------------ data

    public async Task<Lead> AddLeadAsync(string tag, string? owner, Action<Lead>? tweak = null)
    {
        _n++;
        var phone = "01711" + (100000 + _n).ToString("D6");
        var email = "person." + tag.ToLowerInvariant() + "@example.test";
        var lead = new Lead
        {
            ReferenceNo = "LT2-" + tag, Name = "Person " + tag, Phone = phone, NormalizedPhone = LeadNormalizer.NormalizePhone(phone),
            Email = email, NormalizedEmail = LeadNormalizer.NormalizeEmail(email), OwnerUserId = owner,
            SourceId = SourceId, StageId = NewStageId
        };
        tweak?.Invoke(lead);
        Db.Leads.Add(lead);
        await Db.SaveChangesAsync();
        return lead;
    }

    public async Task<LeadTask> AddTaskAsync(Lead lead, string assignedTo, bool overdue = true, string title = "Call back")
    {
        var task = new LeadTask
        {
            LeadId = lead.Id, Title = title, AssignedToUserId = assignedTo, CreatedByUserId = assignedTo,
            DueAt = overdue ? DateTime.UtcNow.AddHours(-3) : DateTime.UtcNow.AddDays(2)
        };
        Db.LeadTasks.Add(task);
        await Db.SaveChangesAsync();
        return task;
    }

    public Task<Lead> FreshAsync(int leadId) => Db.Leads.AsNoTracking().FirstAsync(l => l.Id == leadId);

    public void Dispose()
    {
        Scope.Dispose();
        _ownedFactory?.Dispose();
    }
}

/// <summary>
/// The standard visibility matrix. Users: Own1, Own2, Mate (own scope), Outsider (own scope), Mgr (team scope, manages the team that Mate
/// belongs to), All (all scope), NoLead (no lead permission at all). Leads: A1 (Own1), A2 (Own2), T1 (Mate), T2 (unowned, in the team),
/// X1 (Outsider), C1 (created by Own1, owned by Own2).
/// </summary>
internal sealed class LT2Matrix
{
    public string Own1 { get; init; } = "";
    public string Own2 { get; init; } = "";
    public string Mate { get; init; } = "";
    public string Outsider { get; init; } = "";
    public string Mgr { get; init; } = "";
    public string All { get; init; } = "";
    public string NoLead { get; init; } = "";
    public int TeamId { get; init; }
    public Lead A1 { get; init; } = null!;
    public Lead A2 { get; init; } = null!;
    public Lead T1 { get; init; } = null!;
    public Lead T2 { get; init; } = null!;
    public Lead X1 { get; init; } = null!;
    public Lead C1 { get; init; } = null!;

    public Lead[] EveryLead => new[] { A1, A2, T1, T2, X1, C1 };

    public static string[] Refs(IEnumerable<Lead> leads) => leads.Select(l => l.ReferenceNo).OrderBy(x => x, StringComparer.Ordinal).ToArray();

    public (string User, string[] Expected)[] Cases() => new[]
    {
        (Own1, Refs(new[] { A1, C1 })),
        (Own2, Refs(new[] { A2, C1 })),
        (Mate, Refs(new[] { T1 })),
        (Mgr, Refs(new[] { T1, T2 })),
        (Outsider, Refs(new[] { X1 })),
        (All, Refs(EveryLead)),
        (NoLead, Array.Empty<string>())
    };

    public static async Task<LT2Matrix> BuildAsync(LT2World w)
    {
        var staff = new[] { Permissions.Leads.ViewOwn, Permissions.Leads.Edit };
        var own1 = await w.UserAsync("own1", staff);
        var own2 = await w.UserAsync("own2", staff);
        var mate = await w.UserAsync("mate", staff);
        var outsider = await w.UserAsync("outsider", staff);
        var mgr = await w.UserAsync("mgr", staff.Append(Permissions.Leads.ViewTeam).ToArray());
        var all = await w.UserAsync("all", staff.Append(Permissions.Leads.ViewAll).ToArray());
        var noLead = await w.UserAsync("nolead", Permissions.Faqs.View);

        var team = new LeadTeam { NameEn = "LT2 Team", NameBn = "এলটি২ টিম", ManagerUserId = mgr };
        w.Db.LeadTeams.Add(team);
        await w.Db.SaveChangesAsync();
        w.Db.LeadTeamMembers.Add(new LeadTeamMember { TeamId = team.Id, UserId = mate });
        await w.Db.SaveChangesAsync();

        return new LT2Matrix
        {
            Own1 = own1, Own2 = own2, Mate = mate, Outsider = outsider, Mgr = mgr, All = all, NoLead = noLead, TeamId = team.Id,
            A1 = await w.AddLeadAsync("A1", own1),
            A2 = await w.AddLeadAsync("A2", own2),
            T1 = await w.AddLeadAsync("T1", mate),
            T2 = await w.AddLeadAsync("T2", null, l => l.TeamId = team.Id),
            X1 = await w.AddLeadAsync("X1", outsider),
            C1 = await w.AddLeadAsync("C1", own2, l => l.CreatedByUserId = own1)
        };
    }
}

/// <summary>Generic fake for service interfaces. The handler returns the plain result; Task and Task of T are wrapped here.</summary>
public class LT2Proxy : DispatchProxy
{
    public Func<MethodInfo, object?[]?, object?>? Handler { get; set; }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        var result = Handler!(targetMethod!, args);
        var rt = targetMethod!.ReturnType;
        if (rt == typeof(Task)) return Task.CompletedTask;
        if (rt.IsGenericType && rt.GetGenericTypeDefinition() == typeof(Task<>))
        {
            var inner = rt.GetGenericArguments()[0];
            return typeof(Task).GetMethod(nameof(Task.FromResult))!.MakeGenericMethod(inner).Invoke(null, new[] { result });
        }
        return result;
    }

    public static T Create<T>(Func<MethodInfo, object?[]?, object?> handler) where T : class
    {
        var proxy = Create<T, LT2Proxy>();
        ((LT2Proxy)(object)proxy).Handler = handler;
        return proxy;
    }
}

internal static class LT2Text
{
    public static string Utf8(byte[] bytes) => Encoding.UTF8.GetString(bytes);
}
