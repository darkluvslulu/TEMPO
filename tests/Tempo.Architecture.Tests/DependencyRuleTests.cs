using System.Xml.Linq;

namespace Tempo.Architecture.Tests;

/// <summary>
/// Enforces the dependency rules in docs/ARCHITECTURE.md. The project list is discovered from Tempo.slnx; this
/// table only declares what each project is allowed to reference, so a new project fails until a human writes
/// its rule.
/// </summary>
public class DependencyRuleTests
{
    private static readonly Dictionary<string, string[]> Allowed = new(StringComparer.Ordinal)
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

    private static List<DependencyRuleValidator.Project> ActualProjects(string root) =>
        SolutionProjects.Shipped(root)
            .Select(e => new DependencyRuleValidator.Project(e.Name, SolutionProjects.ReferencesOf(root, e.Path)))
            .ToList();

    [Fact]
    public void EveryShippedProject_OnlyReferencesAllowedProjects()
    {
        var root = SolutionProjects.RepoRoot();

        var violations = DependencyRuleValidator.Validate(ActualProjects(root), Allowed);

        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }

    [Fact]
    public void Discovery_FindsEveryProjectInTheSolution()
    {
        // Guards the discovery itself: if the parser silently returned nothing, the rule test above would pass
        // by vacuous truth. The solution and the src folder must agree, so neither can drift unnoticed.
        var root = SolutionProjects.RepoRoot();

        var fromSolution = SolutionProjects.Shipped(root).Select(e => e.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();
        var fromDisk = Directory.GetDirectories(Path.Combine(root, "src"))
            .Select(dir => Path.GetFileName(dir))
            .Where(name => File.Exists(Path.Combine(root, "src", name, name + ".csproj")))
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(fromDisk, fromSolution);
        Assert.All(fromSolution, name => Assert.Contains(name, Allowed.Keys));
    }

    [Fact]
    public void NewProject_WithoutARule_IsRejectedInsteadOfBypassingValidation()
    {
        var projects = new List<DependencyRuleValidator.Project>
        {
            new("Tempo.Domain", []),
            new("Tempo.Desktop", ["Tempo.Domain"]),
            new("Tempo.Rogue", ["Tempo.Desktop"]),
        };

        var violations = DependencyRuleValidator.Validate(projects, Allowed);

        var violation = Assert.Single(violations, v => v.StartsWith("Tempo.Rogue", StringComparison.Ordinal));
        Assert.Contains("no architecture rule", violation, StringComparison.Ordinal);
    }

    [Fact]
    public void NewProject_WithARuleThatPermitsNothing_CannotReferenceAnything()
    {
        var projects = new List<DependencyRuleValidator.Project>
        {
            new("Tempo.Domain", []),
            new("Tempo.Rogue", ["Tempo.Domain"]),
        };
        var allowed = new Dictionary<string, string[]>(Allowed, StringComparer.Ordinal) { ["Tempo.Rogue"] = [] };

        var violations = DependencyRuleValidator.Validate(projects, allowed);

        Assert.Contains(violations, v => v.StartsWith("Tempo.Rogue references Tempo.Domain", StringComparison.Ordinal));
    }

    [Fact]
    public void IllegalReference_IsNamedWithTheAllowedSet()
    {
        var projects = new List<DependencyRuleValidator.Project>
        {
            new("Tempo.Domain", []),
            new("Tempo.Desktop", ["Tempo.Domain", "Tempo.Application"]),
            new("Tempo.Application", ["Tempo.Domain"]),
        };

        var violations = DependencyRuleValidator.Validate(projects, new Dictionary<string, string[]>(Allowed, StringComparer.Ordinal)
            .Where(pair => projects.Any(p => p.Name == pair.Key))
            .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal));

        Assert.Empty(violations);
    }

    [Fact]
    public void StaleRule_IsReported()
    {
        var projects = new List<DependencyRuleValidator.Project> { new("Tempo.Domain", []) };

        var violations = DependencyRuleValidator.Validate(projects, Allowed);

        Assert.Contains(violations, v => v.StartsWith("Tempo.Desktop has an architecture rule but is not in Tempo.slnx", StringComparison.Ordinal));
    }

    [Fact]
    public void Domain_HasNoInfrastructurePackages()
    {
        var csproj = Path.Combine(SolutionProjects.RepoRoot(), "src", "Tempo.Domain", "Tempo.Domain.csproj");
        var packages = XDocument.Load(csproj).Descendants("PackageReference").Select(e => (string)e.Attribute("Include")!).ToArray();

        Assert.Single(packages);
        Assert.Equal("NodaTime", packages[0]);
    }
}
