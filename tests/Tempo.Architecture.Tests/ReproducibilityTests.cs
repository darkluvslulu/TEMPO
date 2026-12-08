namespace Tempo.Architecture.Tests;

/// <summary>
/// P1 reproducibility: the properties that make a build repeatable are configuration, and configuration can be
/// removed by a well-meaning edit. These tests read the files that carry it so the guarantee cannot disappear
/// without a failing test.
/// </summary>
public class ReproducibilityTests
{
    private static string ReadFromRoot(string relativePath)
    {
        var path = Path.Combine(SolutionProjects.RepoRoot(), relativePath);
        Assert.True(File.Exists(path), $"Expected {relativePath} to exist.");
        return File.ReadAllText(path);
    }

    [Fact]
    public void EveryProjectInTheSolution_HasACommittedLockFile()
    {
        var root = SolutionProjects.RepoRoot();

        var missing = SolutionProjects.All(root)
            .Where(e => !File.Exists(Path.Combine(root, e.Path.Replace('/', Path.DirectorySeparatorChar), "..", "packages.lock.json")))
            .Select(e => e.Name)
            .ToList();

        Assert.True(missing.Count == 0, $"Projects without packages.lock.json: {string.Join(", ", missing)}");
    }

    [Fact]
    public void LockFiles_AreNotIgnoredByGit()
    {
        var ignore = Path.Combine(SolutionProjects.RepoRoot(), ".gitignore");
        if (!File.Exists(ignore))
        {
            return;
        }

        var lines = File.ReadAllLines(ignore).Select(l => l.Trim()).ToList();

        Assert.DoesNotContain(lines, l => l is "packages.lock.json" or "*.lock.json" or "**/packages.lock.json");
    }

    [Fact]
    public void Build_EnablesPackageLockFiles()
    {
        var props = ReadFromRoot("Directory.Build.props");

        Assert.Contains("RestorePackagesWithLockFile", props, StringComparison.Ordinal);
    }

    [Fact]
    public void Ci_RestoresInLockedMode()
    {
        var ci = ReadFromRoot(Path.Combine(".github", "workflows", "ci.yml"));

        Assert.Contains("--locked-mode", ci, StringComparison.Ordinal);
    }

    [Fact]
    public void Ci_RunsTheFailClosedAuditToolRatherThanAShellScript()
    {
        var ci = ReadFromRoot(Path.Combine(".github", "workflows", "ci.yml"));

        Assert.Contains("tools/Tempo.DependencyAudit", ci, StringComparison.Ordinal);
        Assert.DoesNotContain("audit-deps.ps1", ci, StringComparison.Ordinal);
    }

    [Fact]
    public void AuditTool_IsPartOfTheSolution()
    {
        var names = SolutionProjects.All().Select(e => e.Name).ToList();

        Assert.Contains("Tempo.DependencyAudit", names);
        Assert.Contains("Tempo.DependencyAudit.Tests", names);
    }
}
