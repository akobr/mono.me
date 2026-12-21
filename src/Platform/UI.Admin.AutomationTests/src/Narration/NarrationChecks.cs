using _42.Testing.UI.Automation;

namespace _42.Platform.UI.Admin.AutomationTests.Narration;

// The rules of the narration checks (NarrationTests), apart from where the tests and their cases come from, so they are
// checked with a step source in memory too:
// - a narrated test starts every step of its one case, in order, once (NarratedStepsAsync, against a step source of the
//   case system, such as the snapshot's);
// - every test of a narrated area links its case and is narrated (NarratedAreas);
// - the snapshot has every case of the tests, with the test that automates it, and no other, and every [TestCase] has an
//   id (SnapshotCases); in a case system whose cases are files at hand (repository mode), which has no snapshot, the
//   files have every case of the tests, and every [TestCase] has an id (LinkedCasesAsync).
// The cases are found by the ids of NarratedTest.Cases: the case system's CanonicalCaseId, as the snapshot keeps them
// and as the case files name their cases (an alias resolved to its case). A variant of the JSON models is a test with
// its case, so its method's steps are checked against the case of each variant, and the snapshot names it as
// "<Class>.<Method>(<variant>)", or as "<Class>.<Method>" for a case that several variants of the method share.
public sealed class NarrationChecks
{
    // The explicit test that reads the snapshot again.
    public const string UpdateSnapshot = "UITESTS_PROFILE=recording dotnet run --project src/Platform/UI.Admin.AutomationTests/src -- --treenode-filter \"/*/*/CaseStepsSnapshotUpdate/*\"";

    private readonly ITestCaseStepSource cases;
    private readonly string casesName;
    private readonly string update;

    // casesName: where the cases are, for the messages (case-steps.json); update: what to do when one is missing there.
    public NarrationChecks(ITestCaseStepSource cases, string casesName, string update)
    {
        ArgumentNullException.ThrowIfNull(cases);
        ArgumentException.ThrowIfNullOrWhiteSpace(casesName);
        ArgumentException.ThrowIfNullOrWhiteSpace(update);

        this.cases = cases;
        this.casesName = casesName;
        this.update = update;
    }

    // The checks against the snapshot's cases.
    public static NarrationChecks ForSnapshot(CaseStepsSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        return new NarrationChecks(snapshot.StepSource(), CaseStepsSnapshot.FileName, "update the snapshot");
    }

    public static IReadOnlyList<string> NarratedAreas(IReadOnlyList<NarratedTest> tests, IReadOnlySet<string> areas)
    {
        ArgumentNullException.ThrowIfNull(tests);
        ArgumentNullException.ThrowIfNull(areas);

        return tests
            .Where(test => areas.Contains(test.Area) && !test.IsNarrated)
            .Select(test => test.Cases.Count == 0
                ? $"{Where(test)}: Tests/{test.Area} is narrated, so the test links its case with [TestCase(id)] and narrates it with Step(n, \"…\") per step."
                : $"{Where(test)}: Tests/{test.Area} is narrated, so its case {string.Join(", ", test.Cases)} needs Step(n, \"…\") per step.")
            .ToList();
    }

    public static IReadOnlyList<string> SnapshotCases(IReadOnlyList<NarratedTest> tests, CaseStepsSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(tests);
        ArgumentNullException.ThrowIfNull(snapshot);

        var problems = new List<string>();
        var cases = snapshot.ById;
        var linked = tests.SelectMany(test => test.Cases.Select(id => (Id: id, Test: test))).ToList();

        foreach (var (id, test) in linked)
        {
            if (!cases.TryGetValue(id, out var testCase))
            {
                problems.Add($"{Where(test)}: case {id} is not in {CaseStepsSnapshot.FileName}.");
            }
            else if (testCase.Test != test.Name && testCase.Test != test.MethodName)
            {
                problems.Add($"{Where(test)}: {CaseStepsSnapshot.FileName} gives case {id} to {testCase.Test}.");
            }
        }

        var ids = linked.Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
        problems.AddRange(snapshot.Cases.Where(item => !ids.Contains(item.Id)).Select(item => $"{CaseStepsSnapshot.FileName}: case {item.Id} ({item.Test}) has no test."));
        problems.AddRange(snapshot.Cases.Where(item => item.Steps.Count == 0).Select(item => $"{CaseStepsSnapshot.FileName}: case {item.Id} ({item.Test}) has no steps."));
        if (problems.Count > 0)
        {
            problems.Add($"Update the snapshot: {UpdateSnapshot}");
        }

        problems.AddRange(BlankCases(tests));
        return problems;
    }

    public static string Where(NarratedTest test)
    {
        ArgumentNullException.ThrowIfNull(test);
        return $"{test.Name} (Tests/{test.File}:{test.Line})";
    }

    public async Task<IReadOnlyList<string>> NarratedStepsAsync(IReadOnlyList<NarratedTest> tests, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tests);

        var problems = new List<string>();
        var unreadable = new HashSet<string>(StringComparer.Ordinal);
        foreach (var test in tests.Where(test => test.IsNarrated))
        {
            if (test.Cases.Count != 1)
            {
                problems.Add($"{Where(test)}: a narrated test links one case; it links {test.Cases.Count}.");
                continue;
            }

            if (await cases.GetCaseAsync(test.Cases[0], cancellationToken) is not { } testCase)
            {
                problems.Add($"{Where(test)}: case {test.Cases[0]} is not in {casesName}; {update}.");
                continue;
            }

            // Once per call, also when several variants of the method narrate it.
            foreach (var unresolved in test.Steps.Where(step => step.Unresolved))
            {
                var problem = $"{test.File}:{unresolved.Line}: Step(…, \"{unresolved.Title}\") has a number the check cannot read; give it as a literal or a constant.";
                if (unreadable.Add(problem))
                {
                    problems.Add(problem);
                }
            }

            var numbers = test.Steps.Where(step => step.Number is not null).Select(step => step.Number!.Value).ToList();
            var expected = Enumerable.Range(1, testCase.Steps.Count).ToList();
            if (!numbers.SequenceEqual(expected))
            {
                problems.Add($"{Where(test)}: the steps are {Join(numbers)}; case {testCase.Id} has {testCase.Steps.Count} steps, so they are {Join(expected)}.");
            }
        }

        return problems;
    }

    // The cases of the tests in the step source, without a snapshot (the case files of repository mode): every case a test
    // links is there, and every [TestCase] has an id. Whether every case file has its test is the system's own check
    // (RepositoryCases.Validate in repository mode).
    public async Task<IReadOnlyList<string>> LinkedCasesAsync(IReadOnlyList<NarratedTest> tests, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tests);

        var problems = new List<string>();
        foreach (var (id, test) in tests.SelectMany(test => test.Cases.Where(id => id.Length > 0).Select(id => (Id: id, Test: test))))
        {
            if (await cases.GetCaseAsync(id, cancellationToken) is null)
            {
                problems.Add($"{Where(test)}: case {id} is not in {casesName}; {update}.");
            }
        }

        problems.AddRange(BlankCases(tests));
        return problems;
    }

    private static IEnumerable<string> BlankCases(IReadOnlyList<NarratedTest> tests)
    {
        return tests.Where(test => test.BlankCases > 0).Select(test => $"{Where(test)}: a [TestCase] has no id.");
    }

    private static string Join(IEnumerable<int> numbers)
    {
        var list = numbers.ToList();
        return list.Count == 0 ? "none" : string.Join(", ", list);
    }
}
