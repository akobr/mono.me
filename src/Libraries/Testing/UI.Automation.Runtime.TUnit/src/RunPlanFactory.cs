using _42.Testing.UI.Automation.Runtime.Planning;
using _42.Testing.UI.Automation.Runtime.Settings;
using TUnit.Core;
using TUnit.Core.Interfaces;

namespace _42.Testing.UI.Automation.Runtime.TUnit;

// TUnit's selected tests as the plan of the run (RunPlan), from Before(TestSession), where the selection is final: the
// identity of each test as for its results (TestIdentityFactory), its cases by system (PlanCases), whether it is
// reported, the skip an attribute decided at registration ([RequiresEngine], [RequiresProvider], a $skip; not the skip
// of a run without a target, which says nothing about the test, and through the settings' redactor, because CI uploads
// the artifacts), the parallel constraints TUnit was told, the ModelHash of its variant of the JSON models, and the keys
// of the shared fixtures its class reads (SharedFixtureRules.KeysOf: from the attributes, so also at a test that an
// attribute skips, whose fixture TUnit never creates). The seed
// is Execution:Seed, fixed, or none; the session replaces it by the seed it draws. A skip decided later (GetSkipReason, a recording selection, Skip.Test) is not in the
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

        var redact = SkipRedactor(settings);
        var noTarget = UiAutomationSession.SkipReason;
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
            SkipOf(item.Context.Execution.SkipReason, noTarget, redact),
            ConstraintsOf(
                item.Context.Parallelism.Constraints,
                item.Context.Parallelism.Limiter,
                DependsOnIds(item.Context.Dependencies.DependsOn.Select(dependency => dependency.TestId), ids)),
            ModelOf(item.Context.Metadata.TestDetails.ClassType, item.Context.Metadata.TestDetails.MethodName, item.Context.Metadata.DisplayName),
            FixturesOf(item.Context.Metadata.TestDetails.ClassType)));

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

    // The fixtures of a test in the plan: the keys of the shared fixtures its class reads; null without any.
    internal static IReadOnlyList<string>? FixturesOf(Type classType)
    {
        return SharedFixtureRules.KeysOf(classType) is { Count: > 0 } keys ? keys : null;
    }

    // The model of a test in the plan: the ModelHash of its variant of the class's JSON models ("sha256:…"), as its
    // input.json declares it, so two plans show which tests got other data; null for a test without JSON models.
    internal static string? ModelOf(Type classType, string methodName, string? displayName)
    {
        return TestIdentityFactory.FindVariant(classType, methodName, displayName)?.ModelHash;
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

    // The redactor of the skips: every secret of the settings and the pool users' e-mail addresses, because CI uploads
    // the artifacts of a public repository.
    internal static Func<string?, string> SkipRedactor(UiAutomationSettings settings)
    {
        return SettingsRedaction.CreateRedactor(settings, includeEmails: true);
    }

    // The skip of a test in the plan: null without a reason and for the reason of a run without a target (noTarget),
    // which says nothing about the test; any other reason redacted.
    internal static string? SkipOf(string? reason, string? noTarget, Func<string?, string> redact)
    {
        ArgumentNullException.ThrowIfNull(redact);

        if (string.IsNullOrWhiteSpace(reason) || string.Equals(reason, noTarget, StringComparison.Ordinal))
        {
            return null;
        }

        return redact(reason);
    }

    // The plan ids of the tests a test waits for, from TUnit's TestIds (planIds: TestId to plan id); a test outside the
    // run keeps its TestId.
    internal static IReadOnlyList<string> DependsOnIds(IEnumerable<string> testIds, IReadOnlyDictionary<string, string> planIds)
    {
        ArgumentNullException.ThrowIfNull(testIds);
        ArgumentNullException.ThrowIfNull(planIds);

        return testIds.Select(testId => planIds.GetValueOrDefault(testId, testId)).ToArray();
    }
}
