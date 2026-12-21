using System.Globalization;
using System.Text.Json;
using _42.Testing.UI.Automation;

namespace _42.Platform.UI.Admin.AutomationTests.Narration;

// Whether the newest recording of a test's case is of the test's source as it is (RecordingFreshnessCheck), through the
// recording source of the case system: the newest complete set of the case (its video is there; a publisher writes it
// last) that has a timeline, and the test's sourceHash in that timeline.json against the test's. Apart from the check's
// settings, so it is checked against recordings in memory.
public static class RecordingFreshness
{
    public const string RecordCommand = "pwsh src/Platform/UI.Admin.AutomationTests/scripts/Record-Tests.ps1";

    // The warnings of the selected tests, as GitHub annotation lines on each test: one per case whose newest recording is
    // missing or of an older source. A case id the case system does not read (normalizeCaseId gives null) is not checked.
    public static async Task<IReadOnlyList<string>> WarningsAsync(
        ITestRecordingSource recordings,
        Func<string, string?> normalizeCaseId,
        IEnumerable<RecordingSelector.SelectedTest> tests,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(recordings);
        ArgumentNullException.ThrowIfNull(normalizeCaseId);
        ArgumentNullException.ThrowIfNull(tests);

        var warnings = new List<string>();
        foreach (var selected in tests)
        {
            var test = selected.Test;
            foreach (var caseId in test.Cases)
            {
                if (normalizeCaseId(caseId) is not { } id)
                {
                    continue;
                }

                var problem = await CheckAsync(recordings, id, test.SourceHash, cancellationToken);
                if (problem is not null)
                {
                    var file = $"{RecordingSelector.ProjectFolder}/Tests/{test.File}";
                    warnings.Add(string.Create(CultureInfo.InvariantCulture, $"::warning file={file},line={test.Line},title=Recording of {test.Name}::{problem} Record it: {RecordCommand}"));
                }
            }
        }

        return warnings;
    }

    // Null when the newest complete recording of the case (an id in the case system's canonical form) is of this source;
    // otherwise what is wrong; a timeline without a sourceHash is of an older version. Throws when the source cannot be
    // read or the timeline is no JSON.
    public static async Task<string?> CheckAsync(ITestRecordingSource recordings, string caseId, string sourceHash, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(recordings);
        ArgumentException.ThrowIfNullOrWhiteSpace(caseId);
        ArgumentNullException.ThrowIfNull(sourceHash);

        var sets = await recordings.ListAsync(caseId, cancellationToken);
        if (sets.Where(set => set.Complete).Select(set => set.Find(RecordingSetFiles.Timeline)).FirstOrDefault(file => file is not null) is not { } timeline)
        {
            return $"{recordings.System} case {caseId} has no complete recording yet.";
        }

        await using var content = await recordings.OpenAsync(timeline, cancellationToken);
        using var document = await JsonDocument.ParseAsync(content, cancellationToken: cancellationToken);
        var recorded = document.RootElement is { ValueKind: JsonValueKind.Object } root
            && root.TryGetProperty("test", out var test) && test.ValueKind == JsonValueKind.Object
            && test.TryGetProperty("sourceHash", out var hash) && hash.ValueKind == JsonValueKind.String
                ? hash.GetString()
                : null;
        return recorded == sourceHash
            ? null
            : $"The newest recording of {recordings.System} case {caseId} ({timeline.Name}) is of an older version of the test.";
    }
}
