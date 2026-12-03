using System.IO.Abstractions;
using _42.Testing.UI.Automation.Runtime.TUnit;

namespace _42.Platform.UI.Admin.AutomationTests.Narration;

// The narration of the tests (Step(n, "…") per step of the Testiny case; docs/Platform/UI.Admin.AutomationTests/
// automation-tests.md, "Narrate a test") against case-steps.json, the snapshot of the cases' steps:
// - a narrated test starts every step of its one case, in order, once (Step("…") without a number may come between);
// - every test of a narrated area (NarratedAreas) links its case and is narrated;
// - every [TestCase] has an id, and the snapshot has every case of the tests, with the test that automates it, and no other.
// Plain TUnit tests, no target; skipped when the test assembly runs outside the repository (the sources are not at hand).
[Category(PlatformCategories.Narration)]
[Unreported]
public sealed class NarrationTests
{
    // The folders of Tests/ whose every test is narrated; an area joins when it is.
    public static readonly IReadOnlySet<string> NarratedAreas = new HashSet<string>(StringComparer.Ordinal)
    {
        "Access",
        "Annotations",
        "Configurations",
        "Graph",
        "KeyValues",
        "Modeling",
        "Monitoring",
        "Navigation",
        "Projects",
        "Settings",
    };

    private const string TestsFolder = "src/Platform/UI.Admin.AutomationTests/src/Tests";

    private static readonly Lazy<(IReadOnlyList<NarratedTest> Tests, CaseStepsSnapshot Snapshot)?> Shared = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    [Test]
    public async Task NarratedTests_StartEveryStepOfTheirCase_InOrder()
    {
        var (tests, snapshot) = Current();
        var cases = snapshot.ById;
        var problems = new List<string>();

        foreach (var test in tests.Where(test => test.IsNarrated))
        {
            if (test.Cases.Count != 1)
            {
                problems.Add($"{Where(test)}: a narrated test links one case; it links {test.Cases.Count}.");
                continue;
            }

            if (!cases.TryGetValue(test.Cases[0], out var testCase))
            {
                problems.Add($"{Where(test)}: case {test.Cases[0]} is not in {CaseStepsSnapshot.FileName}; update the snapshot.");
                continue;
            }

            foreach (var unresolved in test.Steps.Where(step => step.Unresolved))
            {
                problems.Add($"{test.File}:{unresolved.Line}: Step(…, \"{unresolved.Title}\") has a number the check cannot read; give it as a literal or a constant.");
            }

            var numbers = test.Steps.Where(step => step.Number is not null).Select(step => step.Number!.Value).ToList();
            var expected = Enumerable.Range(1, testCase.Steps.Count).ToList();
            if (!numbers.SequenceEqual(expected))
            {
                problems.Add($"{Where(test)}: the steps are {Join(numbers)}; case {testCase.Id} has {testCase.Steps.Count} steps, so they are {Join(expected)}.");
            }
        }

        await Assert.That(problems).IsEmpty().Because(string.Join(Environment.NewLine, problems));
    }

    [Test]
    public async Task TheTestsOfANarratedArea_AreNarrated()
    {
        var (tests, _) = Current();
        var problems = tests
            .Where(test => NarratedAreas.Contains(test.Area) && !test.IsNarrated)
            .Select(test => test.Cases.Count == 0
                ? $"{Where(test)}: Tests/{test.Area} is narrated, so the test links its case with [TestCase(id)] and narrates it with Step(n, \"…\") per step."
                : $"{Where(test)}: Tests/{test.Area} is narrated, so its case {string.Join(", ", test.Cases)} needs Step(n, \"…\") per step.")
            .ToList();

        await Assert.That(problems).IsEmpty().Because(string.Join(Environment.NewLine, problems));
    }

    [Test]
    public async Task TheSnapshot_HasEveryCaseOfTheTests_AndNoOther()
    {
        var (tests, snapshot) = Current();
        var problems = new List<string>();
        var cases = snapshot.ById;
        var linked = tests.SelectMany(test => test.Cases.Select(id => (Id: id, Test: test))).ToList();

        foreach (var (id, test) in linked)
        {
            if (!cases.TryGetValue(id, out var testCase))
            {
                problems.Add($"{Where(test)}: case {id} is not in {CaseStepsSnapshot.FileName}.");
            }
            else if (testCase.Test != test.Name)
            {
                problems.Add($"{Where(test)}: {CaseStepsSnapshot.FileName} gives case {id} to {testCase.Test}.");
            }
        }

        var ids = linked.Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
        problems.AddRange(snapshot.Cases.Where(item => !ids.Contains(item.Id)).Select(item => $"{CaseStepsSnapshot.FileName}: case {item.Id} ({item.Test}) has no test."));
        problems.AddRange(snapshot.Cases.Where(item => item.Steps.Count == 0).Select(item => $"{CaseStepsSnapshot.FileName}: case {item.Id} ({item.Test}) has no steps."));
        if (problems.Count > 0)
        {
            problems.Add("Update the snapshot: UITESTS_PROFILE=recording dotnet run --project src/Platform/UI.Admin.AutomationTests/src -- --treenode-filter \"/*/*/CaseStepsSnapshotUpdate/*\"");
        }

        problems.AddRange(tests.Where(test => test.BlankCases > 0).Select(test => $"{Where(test)}: a [TestCase] has no id."));

        await Assert.That(problems).IsEmpty().Because(string.Join(Environment.NewLine, problems));
    }

    internal static string? FindRepository(IFileSystem fileSystem)
    {
        for (var directory = AppContext.BaseDirectory; !string.IsNullOrEmpty(directory); directory = fileSystem.Path.GetDirectoryName(directory))
        {
            if (fileSystem.File.Exists(fileSystem.Path.Combine(directory, "42.mono.slnx")))
            {
                return directory;
            }
        }

        return null;
    }

    private static (IReadOnlyList<NarratedTest> Tests, CaseStepsSnapshot Snapshot) Current()
    {
        if (Shared.Value is not { } loaded)
        {
            Skip.Test("The test assembly runs outside the repository, so the tests' sources and case-steps.json are not at hand.");
            throw new InvalidOperationException("Unreachable.");
        }

        return loaded;
    }

    private static (IReadOnlyList<NarratedTest> Tests, CaseStepsSnapshot Snapshot)? Load()
    {
        var fileSystem = new FileSystem();
        if (FindRepository(fileSystem) is not { } repository)
        {
            return null;
        }

        var tests = TestNarration.Read(fileSystem, fileSystem.Path.Combine(repository, TestsFolder));
        var snapshot = CaseStepsSnapshot.Read(fileSystem, fileSystem.Path.Combine(repository, CaseStepsSnapshot.RepositoryPath));
        return (tests, snapshot);
    }

    private static string Where(NarratedTest test)
    {
        return $"{test.Name} (Tests/{test.File}:{test.Line})";
    }

    private static string Join(IEnumerable<int> numbers)
    {
        var list = numbers.ToList();
        return list.Count == 0 ? "none" : string.Join(", ", list);
    }
}
