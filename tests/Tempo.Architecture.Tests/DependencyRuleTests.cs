using System.Xml.Linq;

namespace Tempo.Architecture.Tests;

/// <summary>Enforces the dependency rules in docs/ARCHITECTURE.md by inspecting ProjectReference items.</summary>
public class DependencyRuleTests
{
    private static readonly Dictionary<string, string[]> Allowed = new()
    {
        ["Tempo.Domain"] = [],
        ["Tempo.Application"] = ["Tempo.Domain"],
        ["Tempo.Calendar"] = ["Tempo.Domain"],
        ["Tempo.Recurrence"] = ["Tempo.Domain"],
        ["Tempo.State"] = ["Tempo.Domain"],
        ["Tempo.Persistence.Sqlite"] = ["Tempo.Domain", "Tempo.Application"],
        ["Tempo.Sync.Protocol"] = ["Tempo.Domain"],
        ["Tempo.Sync.Client"] = ["Tempo.Application", "Tempo.Sync.Protocol"],
        ["Tempo.Diagnostics"] = [],
        ["Tempo.ImportExport"] = ["Tempo.Domain"],
        ["Tempo.Notifications"] = ["Tempo.Application"],
        ["Tempo.Server"] = ["Tempo.Domain", "Tempo.Sync.Protocol"],
        ["Tempo.Desktop"] = ["Tempo.Domain", "Tempo.Application", "Tempo.Persistence.Sqlite", "Tempo.Sync.Client", "Tempo.Diagnostics"],
    };

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Tempo.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Tempo.slnx not found above test output.");
    }

    [Fact]
    public void EveryProject_OnlyReferencesAllowedProjects()
    {
        var root = RepoRoot();
        foreach (var (project, allowed) in Allowed)
        {
            var csproj = Path.Combine(root, "src", project, project + ".csproj");
            Assert.True(File.Exists(csproj), $"Missing {csproj}");
            var refs = XDocument.Load(csproj).Descendants("ProjectReference")
                .Select(e => Path.GetFileNameWithoutExtension((string)e.Attribute("Include")!))
                .ToArray();
            var illegal = refs.Except(allowed).ToArray();
            Assert.True(illegal.Length == 0, $"{project} has illegal references: {string.Join(", ", illegal)}");
        }
    }

    [Fact]
    public void Domain_HasNoInfrastructurePackages()
    {
        var csproj = Path.Combine(RepoRoot(), "src", "Tempo.Domain", "Tempo.Domain.csproj");
        var packages = XDocument.Load(csproj).Descendants("PackageReference").Select(e => (string)e.Attribute("Include")!).ToArray();
        Assert.Single(packages);
        Assert.Equal("NodaTime", packages[0]);
    }
}
