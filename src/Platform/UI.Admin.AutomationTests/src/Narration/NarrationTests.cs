using System.IO.Abstractions;
using _42.Testing.UI.Automation.Runtime.TUnit;

namespace _42.Platform.UI.Admin.AutomationTests.Narration;

// The narration of the tests (Step(n, "…") per step of the case; docs/Platform/UI.Admin.AutomationTests/
// automation-tests.md, "Narrate a test") against case-steps.json, the snapshot of the cases' steps in their case system
// (the rules are NarrationChecks'; the ids of the tests' links in the canonical form of the snapshot's system):
// - a narrated test starts every step of its one case, in order, once (Step("…") without a number may come between);
// - every test of a narrated area (NarratedAreas) links its case and is narrated;
// - every [TestCase] has an id, and the snapshot has every case of the tests, with the test that automates it, and no other.
// A case system whose cases are files at hand (CaseSystem.ReadsLocalCases: repository mode, Reporting:CaseSystem
// Repository) needs no snapshot: the checks read its case files through its step source, with the ids of its
// CanonicalCaseId (an alias resolved to its case), and the last check asks only that the files have every case of the
// tests. The suite registers Testiny alone (PlatformAutomationSetup), so it reads the snapshot.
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

    private static readonly Lazy<Loaded?> Shared = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    [Test]
    public async Task NarratedTests_StartEveryStepOfTheirCase_InOrder(CancellationToken cancellationToken)
    {
        var loaded = Current();
        var problems = await loaded.Checks.NarratedStepsAsync(loaded.Tests, cancellationToken);

        await Assert.That(problems).IsEmpty().Because(string.Join(Environment.NewLine, problems));
    }

    [Test]
    public async Task TheTestsOfANarratedArea_AreNarrated()
    {
        var loaded = Current();
        var problems = NarrationChecks.NarratedAreas(loaded.Tests, NarratedAreas);

        await Assert.That(problems).IsEmpty().Because(string.Join(Environment.NewLine, problems));
    }

    // Without a snapshot (a case system whose cases are files at hand), the case files have every case of the tests.
    [Test]
    public async Task TheSnapshot_HasEveryCaseOfTheTests_AndNoOther(CancellationToken cancellationToken)
    {
        var loaded = Current();
        var problems = loaded.Snapshot is { } snapshot
            ? NarrationChecks.SnapshotCases(loaded.Tests, snapshot)
            : await loaded.Checks.LinkedCasesAsync(loaded.Tests, cancellationToken);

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

    private static Loaded Current()
    {
        if (Shared.Value is not { } loaded)
        {
            Skip.Test("The test assembly runs outside the repository, so the tests' sources and case-steps.json are not at hand.");
            throw new InvalidOperationException("Unreachable.");
        }

        return loaded;
    }

    private static Loaded? Load()
    {
        var fileSystem = new FileSystem();
        if (FindRepository(fileSystem) is not { } repository)
        {
            return null;
        }

        var testsFolder = fileSystem.Path.Combine(repository, TestsFolder);

        // A case system whose cases are files at hand: its case files, the ids of the tests' links as its cases have them.
        if (ToolSettings.FindCaseSystem(ToolSettings.Load()) is { ReadsLocalCases: true } local)
        {
            var linked = TestNarration.Read(fileSystem, testsFolder, local.CanonicalCaseId);
            return new Loaded(linked, null, new NarrationChecks(local.CreateStepSource(), $"the {local.System} case files", "add its case file"));
        }

        // The ids of the tests' links in the canonical form of the system the snapshot was read from, as its cases have them.
        var snapshot = CaseStepsSnapshot.Read(fileSystem, fileSystem.Path.Combine(repository, CaseStepsSnapshot.RepositoryPath));
        var system = snapshot.System is { Length: > 0 } name
            ? ToolSettings.Provider(name)
            : throw new InvalidDataException($"{CaseStepsSnapshot.FileName} names no case system (\"system\"); update the snapshot: {NarrationChecks.UpdateSnapshot}");
        var tests = TestNarration.Read(fileSystem, testsFolder, system.NormalizeCaseId);
        return new Loaded(tests, snapshot, NarrationChecks.ForSnapshot(snapshot));
    }

    // The tests with their narration, the snapshot (none for a case system whose cases are files at hand) and the checks
    // against the cases.
    private sealed record Loaded(IReadOnlyList<NarratedTest> Tests, CaseStepsSnapshot? Snapshot, NarrationChecks Checks);
}
