using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using BakkahHolding.Infrastructure.Auditing;
using BakkahHolding.Infrastructure.Data;

namespace BakkahHolding.Tests.Sql;

/// <summary>
/// Locates the SQL Server used by the SQL-backed integration tests. The connection comes from the environment
/// variable BAKKAH_TEST_SQL, or - when that is not set - from the server, user and password of
/// ConnectionStrings:TestSql in src/BakkahHolding.Web/appsettings.Development.json. Nothing here ever prints
/// the connection string. When the server cannot be reached every [SqlFact] is skipped with a clear message.
/// </summary>
public static class SqlTestServer
{
    public const string EnvVar = "BAKKAH_TEST_SQL";

    private static readonly Lazy<(string? Master, string Reason)> Probe = new(ProbeServer);

    /// <summary>Connection string to the master database, or null when no reachable server is available.</summary>
    public static string? MasterConnectionString => Probe.Value.Master;

    public static string SkipReason => Probe.Value.Reason;

    private static (string? Master, string Reason) ProbeServer()
    {
        const string hint = " Set the " + EnvVar + " environment variable to a SQL Server connection string (the account needs CREATE DATABASE) to run the SQL Server tests.";

        string? raw = Environment.GetEnvironmentVariable(EnvVar);
        if (string.IsNullOrWhiteSpace(raw))
        {
            try
            {
                var path = TestPaths.WebProject("appsettings.Development.json");
                if (File.Exists(path))
                {
                    using var doc = JsonDocument.Parse(File.ReadAllText(path), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
                    if (doc.RootElement.TryGetProperty("ConnectionStrings", out var cs)
                        && cs.TryGetProperty("TestSql", out var def)
                        && def.ValueKind == JsonValueKind.String)
                    {
                        raw = def.GetString();
                    }
                }
            }
            catch (Exception)
            {
                raw = null;
            }
        }

        if (string.IsNullOrWhiteSpace(raw))
            return (null, "SQL Server tests skipped: no connection string available." + hint);

        try
        {
            var b = new SqlConnectionStringBuilder(raw)
            {
                InitialCatalog = "master",
                ConnectTimeout = 5,
                TrustServerCertificate = true,
                MultipleActiveResultSets = true,
            };
            using var conn = new SqlConnection(b.ConnectionString);
            conn.Open();
            return (b.ConnectionString, "");
        }
        catch (Exception ex)
        {
            // Only the exception type is reported: the message could contain the server address or login.
            return (null, "SQL Server tests skipped: the test SQL Server is unreachable (" + ex.GetType().Name + ")." + hint);
        }
    }
}

/// <summary>[Fact] that is skipped (not failed) when the test SQL Server is unreachable.</summary>
public sealed class SqlFactAttribute : FactAttribute
{
    public SqlFactAttribute()
    {
        if (SqlTestServer.MasterConnectionString == null) Skip = SqlTestServer.SkipReason;
    }
}

/// <summary>A throwaway database (bakkah_test_guid) on the test SQL Server; dropped on dispose.</summary>
public sealed class SqlTestDatabase : IAsyncDisposable
{
    private readonly string _master;

    private SqlTestDatabase(string name, string connectionString, string master)
    {
        Name = name;
        ConnectionString = connectionString;
        _master = master;
    }

    public string Name { get; }
    public string ConnectionString { get; }

    public static async Task<SqlTestDatabase> CreateAsync()
    {
        var master = SqlTestServer.MasterConnectionString ?? throw new InvalidOperationException(SqlTestServer.SkipReason);
        var name = "bakkah_test_" + Guid.NewGuid().ToString("N");
        await using (var conn = new SqlConnection(master))
        {
            await conn.OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = $"CREATE DATABASE [{name}]";
            await cmd.ExecuteNonQueryAsync();
        }
        var cs = new SqlConnectionStringBuilder(master) { InitialCatalog = name }.ConnectionString;
        return new SqlTestDatabase(name, cs, master);
    }

    public DbContextOptions<ApplicationDbContext> Options() =>
        new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlServer(ConnectionString)
            .ConfigureWarnings(w => w.Ignore(CoreEventId.PossibleIncorrectRequiredNavigationWithQueryFilterInteractionWarning))
            .Options;

    public ApplicationDbContext NewContext() => new(Options());

    /// <summary>Applies the real EF migrations (the exact path production uses).</summary>
    public async Task MigrateAsync()
    {
        await using var ctx = NewContext();
        await ctx.Database.MigrateAsync();
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            SqlConnection.ClearAllPools();
            await using var conn = new SqlConnection(_master);
            await conn.OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText =
                $"IF DB_ID(N'{Name}') IS NOT NULL BEGIN ALTER DATABASE [{Name}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{Name}]; END";
            await cmd.ExecuteNonQueryAsync();
        }
        catch (Exception)
        {
            // Best effort: a failed drop must not hide a test result.
        }
    }
}

/// <summary>Class fixture: one migrated throwaway database. Does nothing when the server is unreachable.</summary>
public class SqlDbFixture : IAsyncLifetime
{
    public SqlTestDatabase? Db { get; protected set; }

    public ApplicationDbContext NewContext() =>
        (Db ?? throw new InvalidOperationException(SqlTestServer.SkipReason)).NewContext();

    public virtual async Task InitializeAsync()
    {
        if (SqlTestServer.MasterConnectionString == null) return;
        Db = await SqlTestDatabase.CreateAsync();
        await Db.MigrateAsync();
    }

    public virtual async Task DisposeAsync()
    {
        if (Db != null) await Db.DisposeAsync();
    }
}

/// <summary>Class fixture: migrated database plus the real web application wired to it (no start-up background work).</summary>
public sealed class SqlAppFixture : SqlDbFixture
{
    public const string AdminPassword = "Test-Admin-Pass-123";

    public SqlWebFactory? Factory { get; private set; }

    public IServiceProvider Services =>
        (Factory ?? throw new InvalidOperationException(SqlTestServer.SkipReason)).Services;

    public override async Task InitializeAsync()
    {
        await base.InitializeAsync();
        if (Db != null) Factory = new SqlWebFactory(Db);
    }

    /// <summary>Runs the production seed (idempotent) against the real database.</summary>
    public Task SeedAsync() => DataSeeder.SeedDataAsync(Services, runMigrations: false, runSeeding: true);

    public override async Task DisposeAsync()
    {
        if (Factory != null) await Factory.DisposeAsync();
        await base.DisposeAsync();
    }
}

/// <summary>The real web application in-process, using the throwaway SQL Server database.</summary>
public sealed class SqlWebFactory : WebApplicationFactory<Program>
{
    private readonly SqlTestDatabase _db;
    private readonly Action<IServiceCollection>? _configure;

    static SqlWebFactory()
    {
        // The application refuses to start without a connection string; the real one is injected below.
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection")))
            Environment.SetEnvironmentVariable("ConnectionStrings__DefaultConnection", "Server=(local);Database=BakkahTestsNotUsed;Trusted_Connection=True;TrustServerCertificate=True");
        Environment.SetEnvironmentVariable("Database__MigrateOnStartup", "false");
        Environment.SetEnvironmentVariable("Database__SeedOnStartup", "false");
    }

    public SqlWebFactory(SqlTestDatabase db, Action<IServiceCollection>? configure = null)
    {
        _db = db;
        _configure = configure;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration((_, cfg) => cfg.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Seed:AdminPassword"] = SqlAppFixture.AdminPassword,
            ["Database:MigrateOnStartup"] = "false",
            ["Database:SeedOnStartup"] = "false",
        }));

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<DbContextOptions<ApplicationDbContext>>();
            services.RemoveAll<DbContextOptions>();
            foreach (var d in services.Where(d => d.ServiceType.IsGenericType
                         && d.ServiceType.GetGenericArguments().Any(a => a == typeof(ApplicationDbContext))).ToList())
            {
                services.Remove(d);
            }

            // Same shape as production (audit interceptor + retrying execution strategy), pointed at the test database.
            services.AddDbContext<ApplicationDbContext>((sp, options) =>
                options.AddInterceptors(sp.GetRequiredService<AuditSaveChangesInterceptor>())
                    .ConfigureWarnings(w => w.Ignore(CoreEventId.PossibleIncorrectRequiredNavigationWithQueryFilterInteractionWarning))
                    .UseSqlServer(_db.ConnectionString, sql =>
                    {
                        sql.MigrationsAssembly(typeof(ApplicationDbContext).Assembly.FullName);
                        sql.EnableRetryOnFailure(maxRetryCount: 5, maxRetryDelay: TimeSpan.FromSeconds(5), errorNumbersToAdd: null);
                    }));

            foreach (var d in services.Where(d => d.ServiceType == typeof(IHostedService)).ToList())
            {
                services.Remove(d);
            }

            _configure?.Invoke(services);
        });
    }
}
