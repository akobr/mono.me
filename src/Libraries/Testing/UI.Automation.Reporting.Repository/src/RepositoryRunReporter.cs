using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace _42.Testing.UI.Automation.Reporting.Repository;

// Reports a run into the recording store (Reporting:Repository:Runs): at its end, the folder
// runs/<yyyyMMdd-HHmmss of its start, UTC>-<commit7> (below Recording:Store:Prefix, which the runtime applies) gets
// results.jsonl, in the runtime's format with the case links named by the cases' ids, and summary.md
// (RepositoryRunSummary). A folder the store has already (another run of the same second and commit) is not touched: the
// run takes the next free name, <name>-2 and so on. The last report of each test counts. Without a store (Runs is off)
// it writes nothing.
public sealed class RepositoryRunReporter : ITestRunReporter
{
    public const string ResultsFileName = "results.jsonl";

    private const int MaxFolderAttempts = 10;

    // The cases whose recordings the summary lists at the same time: a list is a request in a store such as Azure Blob.
    private const int MaxParallelLists = 8;

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private readonly IRecordingStore? store;
    private readonly Lazy<RepositoryCaseCatalog> cases;
    private readonly RepositoryOptions options;
    private readonly ILogger logger;
    private readonly object gate = new();
    private readonly OrderedDictionary<string, TestResultReport> results = new(StringComparer.Ordinal);
    private TestRunDescriptor? run;
    private IReadOnlyList<TestIdentity> planned = [];

    // store: null to write nothing. commit: the short commit of the run's folder name.
    public RepositoryRunReporter(IRecordingStore? store, Func<RepositoryCaseCatalog> cases, RepositoryOptions options, string commit, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(cases);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(commit);

        this.store = store;
        this.cases = new Lazy<RepositoryCaseCatalog>(cases);
        this.options = options;
        this.logger = logger ?? NullLogger.Instance;
        Commit = ShortCommit(commit);
    }

    public string System => RepositoryProvider.SystemName;

    // The store has no web page of its own.
    public Uri? RunUrl => null;

    // The short commit of the run's folder name: letters, digits and '_' of the first 7 characters, or "local".
    public string Commit { get; }

    // The run's folder in the store once CompleteAsync wrote it, e.g. runs/20261219-101500-3a6b6db.
    public string? RunFolder { get; private set; }

    // The first 7 characters of the commit, without the characters a name of the store cannot hold; "local" for none.
    public static string ShortCommit(string? commit)
    {
        var kept = new string([.. RecordingSetName.ShortCommit(commit ?? string.Empty).Where(character => char.IsAsciiLetterOrDigit(character) || character == '_')]);
        return kept.Length == 0 ? "local" : kept;
    }

    // runs/<yyyyMMdd-HHmmss>-<commit7>.
    public static string FolderOf(TestRunDescriptor run, string commit)
    {
        ArgumentNullException.ThrowIfNull(run);
        return string.Create(CultureInfo.InvariantCulture, $"{RepositoryOptions.RunsFolder}/{run.StartedAt.ToUniversalTime():yyyyMMdd-HHmmss}-{ShortCommit(commit)}");
    }

    public Task StartAsync(TestRunDescriptor run, IReadOnlyList<TestIdentity> plannedTests, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(plannedTests);

        lock (gate)
        {
            this.run = run;
            planned = [.. plannedTests];
        }

        return Task.CompletedTask;
    }

    public Task ReportAsync(IReadOnlyList<TestResultReport> results, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(results);

        lock (gate)
        {
            foreach (var result in results)
            {
                this.results[result.Test.Id] = result;
            }
        }

        return Task.CompletedTask;
    }

    public async Task CompleteAsync(TestRunSummary summary, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(summary);

        TestRunDescriptor? started;
        IReadOnlyList<TestIdentity> plannedTests;
        IReadOnlyList<TestResultReport> reported;
        lock (gate)
        {
            started = run;
            plannedTests = planned;
            reported = [.. results.Values];
        }

        if (store is null || started is null)
        {
            return;
        }

        var catalog = cases.Value;
        var folder = await PutResultsAsync(store, started, Results(started, plannedTests, reported, catalog), cancellationToken);

        var (collected, unlinked) = RepositoryRunSummary.Collect(plannedTests, reported, catalog);
        var withSets = new RepositoryRunCase[collected.Count];
        await Parallel.ForEachAsync(
            Enumerable.Range(0, collected.Count),
            new ParallelOptions { MaxDegreeOfParallelism = MaxParallelLists, CancellationToken = cancellationToken },
            async (index, token) => withSets[index] = collected[index] with { Sets = await SetsAsync(store, collected[index].Case.Id, token) });

        var text = RepositoryRunSummary.Write(started, summary, Commit, withSets, unlinked, options);
        await using (var content = new MemoryStream(Utf8.GetBytes(text)))
        {
            await store.PutAsync(RecordingStorePaths.Combine(folder, RepositoryRunSummary.FileName), content, "text/markdown; charset=utf-8", cancellationToken);
        }

        RunFolder = folder;
        logger.LogInformation("The run {RunId} is in the recording store ({Kind}): {Folder}/{Summary}.", started.RunId, store.Kind, folder, RepositoryRunSummary.FileName);
    }

    public ValueTask DisposeAsync()
    {
        return ValueTask.CompletedTask;
    }

    // The case links of a test meant for the repository, named by their cases' ids; a link that finds no case stays.
    internal static TestIdentity Named(TestIdentity test, RepositoryCaseCatalog catalog)
    {
        var links = test.Cases
            .Select(link => link.AppliesTo(RepositoryProvider.SystemName) && catalog.Find(link.Id) is { } testCase ? link with { Id = testCase.Id } : link)
            .Distinct()
            .ToArray();
        return test with { Cases = links };
    }

    private static string Results(TestRunDescriptor run, IReadOnlyList<TestIdentity> planned, IReadOnlyList<TestResultReport> results, RepositoryCaseCatalog catalog)
    {
        var text = new StringBuilder();
        var first = new RepositoryResultsLine(RepositoryResultsLine.RunKind, Run: run, PlannedTests: [.. planned.Select(test => Named(test, catalog))]);
        text.Append(JsonSerializer.Serialize(first, RepositoryJsonContext.Default.RepositoryResultsLine)).Append('\n');
        foreach (var result in results)
        {
            var line = new RepositoryResultsLine(RepositoryResultsLine.ResultKind, Result: result with { Test = Named(result.Test, catalog) });
            text.Append(JsonSerializer.Serialize(line, RepositoryJsonContext.Default.RepositoryResultsLine)).Append('\n');
        }

        return text.ToString();
    }

    // The sets of a case for the summary; a store that cannot list them leaves the case without links.
    private async Task<IReadOnlyList<RecordingSet>> SetsAsync(IRecordingStore recordingStore, string caseId, CancellationToken cancellationToken)
    {
        try
        {
            return await RecordingStoreSets.ListAsync(recordingStore, System, caseId, caseId, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("The recordings of case {Case} are not linked in the run's summary: {Message}", caseId, exception.Message);
            return [];
        }
    }

    // The first free folder of the run: one the store has no file in, and whose results.jsonl is not written meanwhile.
    private async Task<string> PutResultsAsync(IRecordingStore recordingStore, TestRunDescriptor started, string text, CancellationToken cancellationToken)
    {
        var name = FolderOf(started, Commit);
        for (var attempt = 1; attempt <= MaxFolderAttempts; attempt++)
        {
            var folder = attempt == 1 ? name : string.Create(CultureInfo.InvariantCulture, $"{name}-{attempt}");
            if ((await recordingStore.ListAsync(folder + RecordingStorePaths.Separator, cancellationToken)).Count > 0)
            {
                continue;
            }

            try
            {
                await using var content = new MemoryStream(Utf8.GetBytes(text));
                await recordingStore.PutAsync(RecordingStorePaths.Combine(folder, ResultsFileName), content, "application/x-ndjson; charset=utf-8", cancellationToken);
                return folder;
            }
            catch (RecordingStoreConflictException)
            {
                // Another run of the same second and commit took the folder meanwhile.
            }
        }

        throw new InvalidOperationException($"The recording store has the folders {name} to {name}-{MaxFolderAttempts} already; the run is not written.");
    }
}
