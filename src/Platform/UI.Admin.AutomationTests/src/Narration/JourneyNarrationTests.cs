using System.IO.Abstractions;
using _42.Testing.UI.Automation.Reporting.Repository;
using _42.Testing.UI.Automation.Runtime.TUnit;

namespace _42.Platform.UI.Admin.AutomationTests.Narration;

// The narration of the journeys (src/Platform/Journeys.AutomationTests/src/Tests) against their case files
// (docs/Platform/Journeys.AutomationTests/cases), by the rules of NarrationChecks: a journey starts every step of its one
// case, in order, once; every folder of Tests/ is narrated, so a new folder is checked without a change here; and every
// case a journey links has its file, with the ids of RepositoryProvider. The journeys' sources are read as text, so this
// suite references no other suite. Whether every case file has its journey is the journey suite's own check
// (CaseFilesTests). Plain TUnit tests, no target; skipped when the test assembly runs outside the repository.
[Category(PlatformCategories.Narration)]
[Unreported]
public sealed class JourneyNarrationTests
{
    private const string TestsFolder = "src/Platform/Journeys.AutomationTests/src/Tests";
    private const string CasesFolder = "docs/Platform/Journeys.AutomationTests/cases";

    private static readonly Lazy<Loaded?> Shared = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    [Test]
    public async Task TheJourneys_StartEveryStepOfTheirCase_InOrder(CancellationToken cancellationToken)
    {
        var loaded = Current();
        var problems = await loaded.Checks.NarratedStepsAsync(loaded.Tests, cancellationToken);

        await Assert.That(loaded.Tests).IsNotEmpty().Because($"{TestsFolder} has the journeys");
        await Assert.That(problems).IsEmpty().Because(string.Join(Environment.NewLine, problems));
    }

    [Test]
    public async Task EveryFolderOfTheJourneys_IsNarrated()
    {
        var loaded = Current();
        var areas = loaded.Tests.Select(test => test.Area).ToHashSet(StringComparer.Ordinal);
        var problems = NarrationChecks.NarratedAreas(loaded.Tests, areas);

        await Assert.That(problems).IsEmpty().Because(string.Join(Environment.NewLine, problems));
    }

    [Test]
    public async Task TheCaseFiles_HaveEveryCaseOfTheJourneys(CancellationToken cancellationToken)
    {
        var loaded = Current();
        var problems = await loaded.Checks.LinkedCasesAsync(loaded.Tests, cancellationToken);

        await Assert.That(problems).IsEmpty().Because(string.Join(Environment.NewLine, problems));
    }

    private static Loaded Current()
    {
        if (Shared.Value is not { } loaded)
        {
            Skip.Test("The test assembly runs outside the repository, so the journeys' sources and case files are not at hand.");
            throw new InvalidOperationException("Unreachable.");
        }

        return loaded;
    }

    private static Loaded? Load()
    {
        var fileSystem = new FileSystem();
        if (NarrationTests.FindRepository(fileSystem) is not { } repository)
        {
            return null;
        }

        var tests = TestNarration.Read(fileSystem, fileSystem.Path.Combine(repository, TestsFolder), RepositoryProvider.Instance.NormalizeCaseId);
        var cases = RepositoryCases.Load(fileSystem.Path.Combine(repository, CasesFolder), fileSystem);
        var checks = new NarrationChecks(new RepositoryStepSource(cases, new RepositoryOptions()), "the journeys' case files", $"add its case file to {CasesFolder}");
        return new Loaded(tests, checks);
    }

    // The journeys with their narration, and the checks against their case files.
    private sealed record Loaded(IReadOnlyList<NarratedTest> Tests, NarrationChecks Checks);
}
