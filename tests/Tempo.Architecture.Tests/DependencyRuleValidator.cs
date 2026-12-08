namespace Tempo.Architecture.Tests;

/// <summary>
/// The rule check as a pure function, so the "a new project cannot bypass validation" behaviour can be tested
/// without adding a project to the repository. The disk-reading test and the regression test exercise the same
/// logic, which is the point: if the regression test passes, the real check is doing the same thing.
/// </summary>
public static class DependencyRuleValidator
{
    public sealed record Project(string Name, IReadOnlyList<string> References);

    /// <summary>
    /// Returns one message per violation. An undeclared project is itself a violation: silently treating an
    /// unknown project as unconstrained would let a new project reference anything and still be green.
    /// </summary>
    public static IReadOnlyList<string> Validate(
        IReadOnlyList<Project> projects,
        IReadOnlyDictionary<string, string[]> allowed,
        IEqualityComparer<string>? comparer = null)
    {
        ArgumentNullException.ThrowIfNull(projects);
        ArgumentNullException.ThrowIfNull(allowed);

        var violations = new List<string>();
        var comparison = comparer ?? StringComparer.Ordinal;

        foreach (var project in projects)
        {
            if (!allowed.TryGetValue(project.Name, out var permitted))
            {
                violations.Add(
                    $"{project.Name} is in Tempo.slnx but has no architecture rule. " +
                    "Add it to DependencyRuleTests.Allowed with the projects it may reference, and to docs/ARCHITECTURE.md.");
                continue;
            }

            foreach (var reference in project.References)
            {
                if (!permitted.Contains(reference, comparison))
                {
                    violations.Add(
                        $"{project.Name} references {reference}, which its rule does not permit. " +
                        $"Allowed: {(permitted.Length == 0 ? "none" : string.Join(", ", permitted))}. " +
                        "Either remove the reference or change the rule in docs/ARCHITECTURE.md and here.");
                }

                if (!allowed.ContainsKey(reference) && !projects.Any(p => comparison.Equals(p.Name, reference)))
                {
                    violations.Add($"{project.Name} references {reference}, which is not a project in this solution.");
                }
            }
        }

        foreach (var stale in allowed.Keys.Where(name => !projects.Any(p => comparison.Equals(p.Name, name))))
        {
            violations.Add(
                $"{stale} has an architecture rule but is not in Tempo.slnx. " +
                "Remove the rule, or restore the project: a rule for a project that is not built proves nothing.");
        }

        return violations;
    }
}
