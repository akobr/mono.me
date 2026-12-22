using System.Globalization;
using System.Text.Json.Serialization;

namespace _42.Testing.UI.Automation.Runtime.Planning;

// The plan of a run, plan.json (RunPlanFile): what the run is going to execute, written before its first test. It holds
// what the commit, the settings and the command line decide, and no results, no run id and no time, so two runs of one
// commit with the same settings and the same filter have the same plan. Suite: the assembly of the suite's setup, or the
// entry assembly without one. Filter: the engine's filter as given, null without one. Seed: the seed of the generated
// data, null when the run draws none. Tests: every selected test, sorted by id. Two equal plans are not equal by ==,
// because a record compares its lists by reference; Compare is the comparison.
public sealed record RunPlan(
    string Schema,
    string Suite,
    [property: JsonPropertyOrder(1)] IReadOnlyList<PlannedTest> Tests,
    string? Filter = null,
    PlanSeed? Seed = null)
{
    public const string SchemaName = "42.ui-automation.plan.v1";

    // Separates the keys of a not-in-parallel constraint when the constraints are sorted.
    private const char KeySeparator = '\u001f';

    // The canonical plan: the schema set, an empty filter null, and the tests, categories, systems, case ids, keys,
    // constraints, dependencies and fixtures sorted ordinally (an id once in its list); a system without ids, constraints
    // without any and an empty list of fixtures are left out. Throws ArgumentException for two tests with one id, because the reports, the seeds of
    // the data and the artifact folders are keyed by it too, and for a null in a list or a group or limiter without a
    // name, which the reader of a file would refuse.
    public static RunPlan Create(string suite, string? filter, PlanSeed? seed, IEnumerable<PlannedTest> tests)
    {
        ArgumentNullException.ThrowIfNull(suite);
        ArgumentNullException.ThrowIfNull(tests);

        var sorted = tests.Select(test => test is null ? throw new ArgumentException("The list 'tests' of the plan holds a null.") : Canonical(test))
            .OrderBy(test => test.Id, StringComparer.Ordinal)
            .ToArray();

        for (var index = 1; index < sorted.Length; index++)
        {
            if (string.Equals(sorted[index - 1].Id, sorted[index].Id, StringComparison.Ordinal))
            {
                throw new ArgumentException($"Two tests of the run have the id '{sorted[index].Id}', so a plan cannot tell them apart.");
            }
        }

        return new RunPlan(SchemaName, suite, sorted, string.IsNullOrWhiteSpace(filter) ? null : filter, seed);
    }

    // How after differs from before: the changes of the run (suite, filter, a fixed seed) first, then the tests by id,
    // each with one change per part that differs. A random seed counts as none, so two runs with random seeds do not
    // differ; a renamed test is one removed and one added. Both plans are made canonical first (Create), so it throws
    // ArgumentException for a plan that Create refuses.
    public static IReadOnlyList<PlanChange> Compare(RunPlan before, RunPlan after)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);

        var earlier = Create(before.Suite, before.Filter, before.Seed, before.Tests);
        var later = Create(after.Suite, after.Filter, after.Seed, after.Tests);

        var changes = new List<PlanChange>();
        AddChange(changes, null, "suite", earlier.Suite, later.Suite);
        AddChange(changes, null, "filter", earlier.Filter, later.Filter);
        AddChange(changes, null, "seed", SeedText(earlier.Seed), SeedText(later.Seed));

        var earlierTests = earlier.Tests.ToDictionary(test => test.Id, StringComparer.Ordinal);
        var laterTests = later.Tests.ToDictionary(test => test.Id, StringComparer.Ordinal);
        foreach (var id in earlierTests.Keys.Union(laterTests.Keys, StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            if (!earlierTests.TryGetValue(id, out var old))
            {
                changes.Add(new PlanChange(PlanChangeKind.Added, id));
            }
            else if (!laterTests.TryGetValue(id, out var current))
            {
                changes.Add(new PlanChange(PlanChangeKind.Removed, id));
            }
            else
            {
                foreach (var (part, oldText, currentText) in PartsOf(old, current))
                {
                    AddChange(changes, id, part, oldText, currentText);
                }
            }
        }

        return changes;
    }

    private static void AddChange(List<PlanChange> changes, string? testId, string part, string? before, string? after)
    {
        var beforeText = PlanChange.Line(before);
        var afterText = PlanChange.Line(after);
        if (!string.Equals(beforeText, afterText, StringComparison.Ordinal))
        {
            changes.Add(new PlanChange(PlanChangeKind.Changed, testId, part, beforeText, afterText));
        }
    }

    // The parts of a test in the order of its changes, each with its text in both plans.
    private static IEnumerable<(string Part, string? Before, string? After)> PartsOf(PlannedTest before, PlannedTest after)
    {
        yield return ("variant", before.Variant, after.Variant);
        yield return ("skip", before.Skip, after.Skip);
        yield return ("model", before.Model, after.Model);
        yield return ("categories", string.Join(", ", before.Categories), string.Join(", ", after.Categories));

        foreach (var system in before.Cases.Keys.Union(after.Cases.Keys, StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            yield return ($"cases {system}", string.Join(", ", before.Cases.GetValueOrDefault(system) ?? []), string.Join(", ", after.Cases.GetValueOrDefault(system) ?? []));
        }

        yield return ("reported", before.Reported ? "true" : "false", after.Reported ? "true" : "false");
        yield return ("notInParallel", ExclusionsText(before.Constraints), ExclusionsText(after.Constraints));
        yield return ("parallelGroups", GroupsText(before.Constraints), GroupsText(after.Constraints));
        yield return ("limiter", LimiterText(before.Constraints), LimiterText(after.Constraints));
        yield return ("dependsOn", string.Join(", ", before.Constraints?.DependsOn ?? []), string.Join(", ", after.Constraints?.DependsOn ?? []));
        yield return ("fixtures", string.Join(", ", before.Fixtures ?? []), string.Join(", ", after.Fixtures ?? []));
    }

    private static string? SeedText(PlanSeed? seed)
    {
        return seed is { Fixed: true } ? seed.Value.ToString(CultureInfo.InvariantCulture) : null;
    }

    // "registration-user (order 2)"; the keys of one constraint joined by " + ", the constraints by "; ", "alone" without keys.
    private static string ExclusionsText(PlanConstraints? constraints)
    {
        return string.Join("; ", (constraints?.NotInParallel ?? []).Select(exclusion =>
            (exclusion.Keys.Count == 0 ? "alone" : string.Join(" + ", exclusion.Keys))
            + (exclusion.Order is { } order ? string.Create(CultureInfo.InvariantCulture, $" (order {order})") : string.Empty)));
    }

    private static string GroupsText(PlanConstraints? constraints)
    {
        return string.Join("; ", (constraints?.ParallelGroups ?? []).Select(group => string.Create(CultureInfo.InvariantCulture, $"{group.Name} (order {group.Order})")));
    }

    private static string? LimiterText(PlanConstraints? constraints)
    {
        return constraints?.Limiter is { } limiter ? string.Create(CultureInfo.InvariantCulture, $"{limiter.Name} (limit {limiter.Limit})") : null;
    }

    private static PlannedTest Canonical(PlannedTest test)
    {
        if (test.Id is null)
        {
            throw new ArgumentException("A test of the plan has no id.");
        }

        if (test.Cases is null)
        {
            throw new ArgumentException($"The test '{test.Id}' has no 'cases'.");
        }

        var cases = new SortedDictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        foreach (var (system, ids) in test.Cases)
        {
            var sorted = Sorted(ids, $"cases {system}", test.Id);
            if (sorted.Length > 0)
            {
                cases[system] = sorted;
            }
        }

        // An empty list of fixtures is none, so it is not in the file.
        var fixtures = test.Fixtures is null ? [] : Sorted(test.Fixtures, "fixtures", test.Id);
        return test with
        {
            Categories = Sorted(test.Categories, "categories", test.Id),
            Cases = cases,
            Constraints = Canonical(test.Constraints, test.Id),
            Fixtures = fixtures.Length == 0 ? null : fixtures,
        };
    }

    private static PlanConstraints? Canonical(PlanConstraints? constraints, string id)
    {
        if (constraints is null)
        {
            return null;
        }

        var exclusions = (constraints.NotInParallel ?? [])
            .Select(exclusion => exclusion is null
                ? throw new ArgumentException($"The list 'notInParallel' of the test '{id}' holds a null.")
                : exclusion with { Keys = Sorted(exclusion.Keys, "notInParallel keys", id) })
            .OrderBy(exclusion => string.Join(KeySeparator, exclusion.Keys), StringComparer.Ordinal)
            .ThenBy(exclusion => exclusion.Keys.Count)
            .ThenBy(exclusion => exclusion.Order ?? int.MinValue)
            .ToArray();
        var groups = (constraints.ParallelGroups ?? [])
            .Select(group => group switch
            {
                null => throw new ArgumentException($"The list 'parallelGroups' of the test '{id}' holds a null."),
                { Name: null } => throw new ArgumentException($"The test '{id}' has a parallel group without a name."),
                _ => group,
            })
            .OrderBy(group => group.Name, StringComparer.Ordinal)
            .ThenBy(group => group.Order)
            .ToArray();
        var dependsOn = constraints.DependsOn is null ? [] : Sorted(constraints.DependsOn, "dependsOn", id);

        // The writer leaves a null name out, and the reader then refuses the file: refused here, so both agree.
        if (constraints.Limiter is { Name: null })
        {
            throw new ArgumentException($"The test '{id}' has a limiter without a name.");
        }

        if (exclusions.Length == 0 && groups.Length == 0 && constraints.Limiter is null && dependsOn.Length == 0)
        {
            return null;
        }

        return new PlanConstraints(
            exclusions.Length == 0 ? null : exclusions,
            groups.Length == 0 ? null : groups,
            constraints.Limiter,
            dependsOn.Length == 0 ? null : dependsOn);
    }

    private static string[] Sorted(IEnumerable<string>? values, string list, string id)
    {
        if (values is null)
        {
            throw new ArgumentException($"The test '{id}' has no '{list}'.");
        }

        var items = values.ToArray();
        if (Array.Exists(items, item => item is null))
        {
            throw new ArgumentException($"The list '{list}' of the test '{id}' holds a null.");
        }

        return items.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
    }
}
