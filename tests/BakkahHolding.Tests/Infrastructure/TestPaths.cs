namespace BakkahHolding.Tests;

/// <summary>Locates repository folders from the test output directory.</summary>
public static class TestPaths
{
    public static string RepoRoot
    {
        get
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "BakkahHolding.slnx"))) dir = dir.Parent;
            return dir?.FullName ?? throw new InvalidOperationException("Could not find BakkahHolding.slnx above " + AppContext.BaseDirectory);
        }
    }

    public static string WebProject(params string[] parts) =>
        Path.Combine(new[] { RepoRoot, "src", "BakkahHolding.Web" }.Concat(parts).ToArray());

    public static string Src(params string[] parts) =>
        Path.Combine(new[] { RepoRoot, "src" }.Concat(parts).ToArray());
}
