using System.Text.RegularExpressions;

namespace BakkahHolding.Tests;

/// <summary>T4: static scan of the source tree for former-owner branding and for the old navy/gold palette.</summary>
public class T4BrandingScanTests
{
    // Assembled from pieces so this file does not contain the forbidden words itself.
    private static readonly string Name1 = "North" + " " + "Avenue";
    private static readonly string Name2 = "North" + "Avenue";
    private static readonly Regex Acronym = new("(?<![A-Za-z0-9])" + "N" + "A" + "P" + "(?![A-Za-z0-9])");
    private static readonly Regex DataUri = new(@"data:[^""')\s]{20,}", RegexOptions.Compiled);

    private static readonly string[] TextExtensions =
        { ".cs", ".cshtml", ".css", ".js", ".json", ".md", ".html", ".txt", ".xml", ".yml", ".yaml", ".config", ".csproj", ".slnx", ".resx" };

    private static readonly string[] SkippedDirs =
        { "bin", "obj", "logs", "DataProtection-Keys", "node_modules", "lib", ".vs", "uploads" };

    private static IEnumerable<string> SourceFiles(string root, bool recursive)
    {
        var option = recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
        foreach (var file in Directory.EnumerateFiles(root, "*.*", option))
        {
            var rel = Path.GetRelativePath(root, file);
            var parts = rel.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (parts.Take(parts.Length - 1).Any(p => SkippedDirs.Contains(p, StringComparer.OrdinalIgnoreCase))) continue;
            var name = Path.GetFileName(file);
            if (name.EndsWith(".min.js", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".min.css", StringComparison.OrdinalIgnoreCase)) continue;
            if (name.StartsWith("appsettings.", StringComparison.OrdinalIgnoreCase) && name.Contains("Development", StringComparison.OrdinalIgnoreCase)) continue; // secrets file, never read
            if (!TextExtensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase)) continue;
            yield return file;
        }
    }

    [Fact]
    public void Source_tree_contains_no_former_owner_branding()
    {
        var hits = new List<string>();
        var files = SourceFiles(TestPaths.Src(), true).Concat(SourceFiles(TestPaths.RepoRoot, false));
        foreach (var file in files)
        {
            string text;
            try { text = File.ReadAllText(file); } catch (IOException) { continue; }
            text = DataUri.Replace(text, "");
            if (text.Contains(Name1, StringComparison.OrdinalIgnoreCase)
                || text.Contains(Name2, StringComparison.OrdinalIgnoreCase)
                || Acronym.IsMatch(text))
                hits.Add(Path.GetRelativePath(TestPaths.RepoRoot, file));
        }
        Assert.True(hits.Count == 0, "Former-owner branding in: " + string.Join(", ", hits));
    }

    [Fact]
    public void Stylesheets_no_longer_use_the_old_navy_and_gold_palette()
    {
        var old = new[] { "#061058", "#d4af37" };
        var hits = new List<string>();
        foreach (var file in SourceFiles(TestPaths.WebProject("wwwroot"), true).Where(f => f.EndsWith(".css", StringComparison.OrdinalIgnoreCase)))
        {
            var text = File.ReadAllText(file);
            if (old.Any(c => text.Contains(c, StringComparison.OrdinalIgnoreCase)))
                hits.Add(Path.GetRelativePath(TestPaths.RepoRoot, file));
        }
        Assert.True(hits.Count == 0, "Old palette in: " + string.Join(", ", hits));
    }

    [Fact]
    public void Views_do_not_use_the_old_navy_and_gold_palette()
    {
        var old = new[] { "#061058", "#d4af37" };
        var hits = new List<string>();
        foreach (var file in SourceFiles(TestPaths.WebProject(), true).Where(f => f.EndsWith(".cshtml", StringComparison.OrdinalIgnoreCase)))
        {
            var text = File.ReadAllText(file);
            if (old.Any(c => text.Contains(c, StringComparison.OrdinalIgnoreCase)))
                hits.Add(Path.GetRelativePath(TestPaths.RepoRoot, file));
        }
        Assert.True(hits.Count == 0, "Old palette in: " + string.Join(", ", hits));
    }

    [Fact]
    public void Dead_code_stubs_are_gone()
    {
        Assert.False(Directory.EnumerateFiles(TestPaths.Src(), "Class1.cs", SearchOption.AllDirectories)
            .Any(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                   && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")));
    }
}
