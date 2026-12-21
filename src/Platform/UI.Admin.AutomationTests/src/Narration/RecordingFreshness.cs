using System.Globalization;
using System.Text.Json;
using _42.Testing.UI.Automation;

namespace _42.Platform.UI.Admin.AutomationTests.Narration;

// Whether the newest recording of a test's case shows the test's source as it is (RecordingFreshnessCheck), through the
// recording source of the case system: the newest complete set of the case and of the test's variant (its video is
// there; a publisher writes it last) that has a timeline, and the test's sourceHash in that timeline.json against the
// test's. For a test that reaches changed code (SelectedTest.Members, a page object or a shared step), the code too: no
// member may differ between the set's commit and the working tree (changedSince, RecordingSelector.ChangedSince), and a
// commit git does not know, such as one of a merged pull request that the merge rebased, may show older code. Apart from
// the check's settings, so it is checked against recordings in memory.
public static class RecordingFreshness
{
    public const string RecordCommand = "pwsh src/Platform/UI.Admin.AutomationTests/scripts/Record-Tests.ps1";

    // The most changed declarations and the most tests a warning names.
    private const int ShownMembers = 3;
    private const int ShownTests = 10;

    // The warnings of the selected tests, as GitHub annotation lines. A test that changed itself (Direct) gets one on the
    // test per case whose newest recording is missing or older; the tests that only use changed code share one line
    // without a file, so a change that hundreds of tests reach does not hide the others. A case id the case system does
    // not read (normalizeCaseId gives null) is not checked. The title has no colon: the workflow's summary cuts a line at
    // its first "::" after the title.
    public static async Task<IReadOnlyList<string>> WarningsAsync(
        ITestRecordingSource recordings,
        Func<string, string?> normalizeCaseId,
        IEnumerable<RecordingSelector.SelectedTest> tests,
        Func<string, IReadOnlySet<string>?> changedSince,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(recordings);
        ArgumentNullException.ThrowIfNull(normalizeCaseId);
        ArgumentNullException.ThrowIfNull(tests);
        ArgumentNullException.ThrowIfNull(changedSince);

        var warnings = new List<string>();
        var stale = new List<RecordingSelector.SelectedTest>();
        foreach (var selected in tests)
        {
            var test = selected.Test;
            var older = false;
            foreach (var caseId in test.Cases)
            {
                if (normalizeCaseId(caseId) is not { } id)
                {
                    continue;
                }

                var problem = await CheckAsync(recordings, id, selected, changedSince, cancellationToken);
                if (problem is null)
                {
                    continue;
                }

                if (selected.Direct)
                {
                    var file = $"{RecordingSelector.ProjectFolder}/Tests/{test.File}";
                    warnings.Add(string.Create(CultureInfo.InvariantCulture, $"::warning file={file},line={test.Line},title=Recording of {test.Name}::{problem} Record it: {RecordCommand}"));
                }
                else
                {
                    older = true;
                }
            }

            if (older)
            {
                stale.Add(selected);
            }
        }

        if (stale.Count > 0)
        {
            warnings.Add(SharedWarning(stale));
        }

        return warnings;
    }

    // Null when the newest complete recording of the case (an id in the case system's canonical form) and of the test's
    // variant is of this source and, for a test with Members, of this code; otherwise what is wrong. A timeline without a
    // sourceHash is of an older version. Throws when the source cannot be read or the timeline is no JSON.
    public static async Task<string?> CheckAsync(
        ITestRecordingSource recordings,
        string caseId,
        RecordingSelector.SelectedTest selected,
        Func<string, IReadOnlySet<string>?> changedSince,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(recordings);
        ArgumentException.ThrowIfNullOrWhiteSpace(caseId);
        ArgumentNullException.ThrowIfNull(selected);
        ArgumentNullException.ThrowIfNull(changedSince);

        var test = selected.Test;
        var sets = await recordings.ListAsync(caseId, cancellationToken);
        var newest = sets
            .Where(set => set.Complete && string.Equals(set.Variant, test.Variant, StringComparison.Ordinal))
            .Select(set => (Set: set, Timeline: set.Find(RecordingSetFiles.Timeline)))
            .FirstOrDefault(item => item.Timeline is not null);
        if (newest.Timeline is not { } timeline)
        {
            return test.Variant is null
                ? $"{recordings.System} case {caseId} has no complete recording yet."
                : $"{recordings.System} case {caseId} has no complete recording of the variant {test.Variant} yet.";
        }

        await using var content = await recordings.OpenAsync(timeline, cancellationToken);
        using var document = await JsonDocument.ParseAsync(content, cancellationToken: cancellationToken);
        var recorded = document.RootElement is { ValueKind: JsonValueKind.Object } root
            && root.TryGetProperty("test", out var recordedTest) && recordedTest.ValueKind == JsonValueKind.Object
            && recordedTest.TryGetProperty("sourceHash", out var hash) && hash.ValueKind == JsonValueKind.String
                ? hash.GetString()
                : null;
        var where = $"The newest recording of {recordings.System} case {caseId} ({timeline.Name})";
        if (recorded != test.SourceHash)
        {
            return $"{where} is of an older version of the test.";
        }

        if (selected.Members.Count == 0)
        {
            return null;
        }

        // The contents at the set's commit, not the order of commits: a change taken back again makes no recording old.
        if (changedSince(newest.Set.Commit) is not { } changed)
        {
            return $"{where} is of commit {newest.Set.Commit}, which is not in this repository, so it may show older code.";
        }

        var newer = selected.Members.Where(changed.Contains).ToList();
        return newer.Count == 0 ? null : $"{where} is older than the change of {Names(newer, ShownMembers)}.";
    }

    // "9 tests use changed code (App.WaitForReadyAsync, …), and their newest recordings do not show it: <tests>."
    private static string SharedWarning(IReadOnlyList<RecordingSelector.SelectedTest> stale)
    {
        var members = stale.SelectMany(item => item.Members).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        var names = stale.Select(item => item.Test.Name).Distinct(StringComparer.Ordinal).ToList();
        var shown = string.Join(", ", names.Take(ShownTests)) + (names.Count > ShownTests ? $", and {names.Count - ShownTests} more" : string.Empty);
        var subject = names.Count == 1
            ? $"1 test uses changed code ({Names(members, ShownMembers)}), and its newest recording does not show it: {shown}. Record it"
            : $"{names.Count} tests use changed code ({Names(members, ShownMembers)}), and their newest recordings do not show it: {shown}. Record them";
        return $"::warning title=Recordings of tests that use changed code::{subject}: {RecordCommand}";
    }

    private static string Names(IReadOnlyList<string> names, int shown)
    {
        return string.Join(", ", names.Take(shown)) + (names.Count > shown ? ", …" : string.Empty);
    }
}
