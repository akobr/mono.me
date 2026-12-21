using _42.Testing.UI.Automation.Runtime.Planning;
using _42.Testing.UI.Automation.Runtime.Settings;
using TUnit.Core;
using TUnit.Core.Interfaces;

namespace _42.Testing.UI.Automation.Runtime.TUnit;

// TUnit's selected tests as the plan of the run (RunPlan), from Before(TestSession), where the selection is final: the
// identity of each test as for its results (TestIdentityFactory), its cases by system (PlanCases), whether it is
// reported, the skip an attribute decided at registration ([RequiresEngine], [RequiresProvider], a $skip; not the skip
// of a run without a target, which says nothing about the test, and through the settings' redactor, because CI uploads
// the artifacts), and the parallel constraints TUnit was told. The seed is Execution:Seed, fixed, or none; the session
// replaces it by the seed it draws. A skip decided later (GetSkipReason, a recording selection, Skip.Test) is not in the
// plan; the results have it.
internal static class RunPlanFactory
{
    // The TestId TUnit gives a test whose data source failed at discovery.
    private const string DataGenerationError = "_DataGenerationError";

    // TUnit's order of a NotInParallelConstraint without one.
    private static readonly int DefaultOrder = new NotInParallelConstraint([]).Order;

    public static RunPlan Create(UiAutomationSettings settings, string suite, string? filter, IReadOnlyList<TestContext> tests, PlanCases cases)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(suite);
        ArgumentNullException.ThrowIfNull(tests);
        ArgumentNullException.ThrowIfNull(cases);

        var redact = SettingsRedaction.CreateRedactor(settings, includeEmails: true);
        var identities = tests.Select(test => (Context: test, Identity: TestIdentityFactory.Create(test))).ToArray();
        var ids = identities
            .GroupBy(item => item.Context.Metadata.TestDetails.TestId, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First().Identity.Id, StringComparer.Ordinal);

        var planned = identities.Select(item => new PlannedTest(
            item.Identity.Id,
            item.Identity.Categories,
            cases.Of(item.Identity.Cases),
            UiAutomationSession.IsReported(item.Context.Metadata.TestDetails.ClassType),
            item.Identity.Variant,
            SkipOf(item.Context, redact),
            ConstraintsOf(
                item.Context.Parallelism.Constraints,
                item.Context.Parallelism.Limiter,
                item.Context.Dependencies.DependsOn.Select(dependency => ids.GetValueOrDefault(dependency.TestId, dependency.TestId)).ToArray())));

        var seed = settings.Execution.Seed is { } value ? new PlanSeed(value, Fixed: true) : null;
        return RunPlan.Create(suite, filter, seed, planned);
    }

    // The constraints of one test; null when it has none. dependsOn: the ids of the plan.
    internal static PlanConstraints? ConstraintsOf(IEnumerable<IParallelConstraint> constraints, IParallelLimit? limiter, IReadOnlyList<string> dependsOn)
    {
        ArgumentNullException.ThrowIfNull(constraints);
        ArgumentNullException.ThrowIfNull(dependsOn);

        var all = constraints.ToArray();
        var exclusions = all.OfType<NotInParallelConstraint>()
            .Select(constraint => new PlanExclusion([.. constraint.NotInParallelConstraintKeys], constraint.Order == DefaultOrder ? null : constraint.Order))
            .ToArray();
        var groups = all.OfType<ParallelGroupConstraint>().Select(constraint => new PlanGroup(constraint.Group, constraint.Order)).ToArray();
        var limit = limiter is null ? null : new PlanLimiter(limiter.GetType().FullName ?? limiter.GetType().Name, limiter.Limit);

        if (exclusions.Length == 0 && groups.Length == 0 && limit is null && dependsOn.Count == 0)
        {
            return null;
        }

        return new PlanConstraints(
            exclusions.Length == 0 ? null : exclusions,
            groups.Length == 0 ? null : groups,
            limit,
            dependsOn.Count == 0 ? null : dependsOn);
    }

    // The TestIds of the tests whose data source failed at discovery and that the filter left out.
    internal static IReadOnlyList<string> LeftOutDataSources(IEnumerable<string> discovered, IEnumerable<string> selected)
    {
        ArgumentNullException.ThrowIfNull(discovered);
        ArgumentNullException.ThrowIfNull(selected);

        var run = selected.ToHashSet(StringComparer.Ordinal);
        return discovered
            .Where(id => id.EndsWith(DataGenerationError, StringComparison.Ordinal) && !run.Contains(id))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();
    }

    private static string? SkipOf(TestContext context, Func<string?, string> redact)
    {
        var reason = context.Execution.SkipReason;
        if (string.IsNullOrWhiteSpace(reason) || string.Equals(reason, UiAutomationSession.SkipReason, StringComparison.Ordinal))
        {
            return null;
        }

        return redact(reason);
    }
}
