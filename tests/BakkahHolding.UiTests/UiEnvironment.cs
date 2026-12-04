using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.Playwright;

namespace BakkahHolding.UiTests;

/// <summary>
/// Decides, once per test run, whether the browser tests can run at all (SQL Server reachable, Chromium installed)
/// and builds the throwaway database connection string. Nothing here ever prints a connection string or password.
/// </summary>
public static class UiEnvironment
{
    public const string InstallCommand =
        "pwsh tests/BakkahHolding.UiTests/bin/Debug/net10.0/playwright.ps1 install chromium";

    /// <summary>Password given to the seeded super admin and used for every test login. Not a real secret.</summary>
    public const string AdminPassword = "Ui-Test-Admin-Pass-123!";

    private static readonly Lazy<string?> _skipReason = new(ComputeSkipReason);
    private static readonly Lazy<string?> _baseConnection = new(FindBaseConnectionString);

    /// <summary>Null when the UI tests can run, otherwise a human readable reason used as the xunit skip message.</summary>
    public static string? SkipReason => _skipReason.Value;

    /// <summary>
    /// Connection string pointing at the server to use (env BAKKAH_TEST_SQL, else the development appsettings).
    /// The Database part is replaced by a throwaway name before use.
    /// </summary>
    public static string? BaseConnectionString => _baseConnection.Value;

    /// <summary>Folder for screenshots (gitignored). Created on demand.</summary>
    public static string ArtifactsDirectory { get; } = ResolveArtifactsDirectory();

    private static string? FindBaseConnectionString()
    {
        var fromEnv = Environment.GetEnvironmentVariable("BAKKAH_TEST_SQL");
        if (!string.IsNullOrWhiteSpace(fromEnv)) return fromEnv;

        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            var candidate = Path.Combine(dir.FullName, "src", "BakkahHolding.Web", "appsettings.Development.json");
            if (File.Exists(candidate))
            {
                try
                {
                    using var doc = JsonDocument.Parse(File.ReadAllText(candidate));
                    if (doc.RootElement.TryGetProperty("ConnectionStrings", out var cs)
                        && cs.TryGetProperty("TestSql", out var dc)
                        && !string.IsNullOrWhiteSpace(dc.GetString()))
                    {
                        return dc.GetString();
                    }
                }
                catch (JsonException)
                {
                    // fall through: no usable connection string
                }
                return null;
            }
            dir = dir.Parent;
        }
        return null;
    }

    /// <summary>Builds the connection string for the throwaway database (same server and credentials, new name).</summary>
    public static string BuildConnectionString(string databaseName)
    {
        var builder = new SqlConnectionStringBuilder(BaseConnectionString!)
        {
            InitialCatalog = databaseName,
            TrustServerCertificate = true,
            MultipleActiveResultSets = true
        };
        return builder.ConnectionString;
    }

    /// <summary>Connection string for the server's master database (used to create and drop the throwaway database).</summary>
    public static string BuildMasterConnectionString() => BuildConnectionString("master");

    private static string? ComputeSkipReason()
    {
        if (string.IsNullOrWhiteSpace(BaseConnectionString))
        {
            return "UI tests skipped: no SQL Server connection. Set env BAKKAH_TEST_SQL (a connection string) "
                   + "or provide src/BakkahHolding.Web/appsettings.Development.json with ConnectionStrings:TestSql.";
        }

        try
        {
            var builder = new SqlConnectionStringBuilder(BuildMasterConnectionString()) { ConnectTimeout = 8 };
            using var connection = new SqlConnection(builder.ConnectionString);
            connection.Open();
        }
        catch (Exception ex)
        {
            return "UI tests skipped: SQL Server is not reachable (" + ex.GetType().Name + "). Start the database container "
                   + "or set env BAKKAH_TEST_SQL.";
        }

        try
        {
            using var playwright = Playwright.CreateAsync().GetAwaiter().GetResult();
            var browser = playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions { Headless = true })
                .GetAwaiter().GetResult();
            browser.CloseAsync().GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            return "UI tests skipped: Playwright Chromium is not installed or cannot start (" + ex.GetType().Name + "). "
                   + "Build the project, then run: " + InstallCommand;
        }

        return null;
    }

    private static string ResolveArtifactsDirectory()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "BakkahHolding.UiTests.csproj")))
            {
                return Path.Combine(dir.FullName, "artifacts");
            }
            dir = dir.Parent;
        }
        return Path.Combine(AppContext.BaseDirectory, "artifacts");
    }
}

/// <summary>[Fact] that is reported as skipped (with the reason) when the browser environment is not available.</summary>
public sealed class UiFactAttribute : FactAttribute
{
    public UiFactAttribute()
    {
        var reason = UiEnvironment.SkipReason;
        if (reason != null) Skip = reason;
    }
}

/// <summary>[Theory] that is reported as skipped (with the reason) when the browser environment is not available.</summary>
public sealed class UiTheoryAttribute : TheoryAttribute
{
    public UiTheoryAttribute()
    {
        var reason = UiEnvironment.SkipReason;
        if (reason != null) Skip = reason;
    }
}
