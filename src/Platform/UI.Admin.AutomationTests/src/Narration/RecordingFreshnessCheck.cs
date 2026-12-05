using System.Globalization;
using System.IO.Abstractions;
using System.Text.Json;
using _42.Testing.UI.Automation.Reporting.Testiny;
using _42.Testing.UI.Automation.Reporting.Testiny.Api;
using _42.Testing.UI.Automation.Runtime.Settings;

namespace _42.Platform.UI.Admin.AutomationTests.Narration;

// The check of a pull request: is the newest recording of each test it changed (RecordingSelector.Changed against
// RECORDING_BASE, origin/main by default) of the test's source as it is? It compares the test's source hash with the
// sourceHash of the newest case-<id>-*.timeline.json on its Testiny case. A missing or older recording is a warning (a
// GitHub annotation line in RECORDING_WARNINGS, and the test's output), never a failure. Explicit: it runs only when a
// filter selects it, with Reporting:Testiny (the recording profile) and its API key.
[Explicit]
[Category(PlatformCategories.Narration)]
public sealed class RecordingFreshnessCheck
{
    [Test]
    public async Task ChangedTests_HaveCurrentRecordings(CancellationToken cancellationToken)
    {
        var fileSystem = new FileSystem();
        var repository = NarrationTests.FindRepository(fileSystem) ?? throw new InvalidOperationException("The test assembly runs outside the repository.");
        var settings = UiAutomationSettingsLoader.Load(new UiAutomationSettingsOptions
        {
            UserSecretsAssembly = System.Reflection.Assembly.GetExecutingAssembly(),
            Profile = Environment.GetEnvironmentVariable(UiAutomationSettingsLoader.ProfileVariable) ?? "recording",
        });

        var options = TestinyReporterProvider.BindOptions(settings.Configuration.GetSection("Reporting:Testiny"));
        using var httpClient = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        var client = new TestinyClient(httpClient, options);

        var baseRef = Environment.GetEnvironmentVariable("RECORDING_BASE") ?? "origin/main";
        var warnings = new List<string>();
        foreach (var selected in new RecordingSelector(fileSystem, repository).Changed(baseRef))
        {
            var test = selected.Test;
            foreach (var caseId in test.Cases)
            {
                var problem = await CheckAsync(client, options.ProjectId, caseId, test.SourceHash, cancellationToken);
                if (problem is not null)
                {
                    var file = $"{RecordingSelector.ProjectFolder}/Tests/{test.File}";
                    warnings.Add(string.Create(CultureInfo.InvariantCulture, $"::warning file={file},line={test.Line},title=Recording of {test.Name}::{problem} Record it: pwsh src/Platform/UI.Admin.AutomationTests/scripts/Record-Tests.ps1"));
                }
            }
        }

        if (Environment.GetEnvironmentVariable("RECORDING_WARNINGS") is { Length: > 0 } output)
        {
            fileSystem.File.WriteAllLines(output, warnings);
        }

        foreach (var warning in warnings)
        {
            Console.WriteLine(warning);
        }

        await Assert.That(warnings.Count).IsGreaterThanOrEqualTo(0);
    }

    // Null when the newest recording of the case is of this source.
    private static async Task<string?> CheckAsync(TestinyClient client, long projectId, string caseId, string sourceHash, CancellationToken cancellationToken)
    {
        if (!TestinyCaseIds.TryParse(caseId, out var id))
        {
            return null;
        }

        // A set is complete when its video is there (the publisher uploads it last), so only such a set's timeline counts.
        var blobs = await client.FindBlobsAsync(projectId, $"case-{id}-%", 200, cancellationToken);
        var videos = blobs.Select(blob => blob.FileName).OfType<string>().Where(name => name.EndsWith(".webm", StringComparison.Ordinal)).Select(name => name[..^".webm".Length]).ToHashSet(StringComparer.Ordinal);
        if (blobs.FirstOrDefault(blob => blob.Id is not null && blob.BlobId is not null
            && blob.FileName is { } name && name.EndsWith(".timeline.json", StringComparison.Ordinal) && videos.Contains(name[..^".timeline.json".Length])) is not { } newest)
        {
            return $"Testiny case {id} has no complete recording yet.";
        }

        var text = await client.DownloadBlobTextAsync(newest.Id!.Value, newest.BlobId!, cancellationToken);
        using var timeline = JsonDocument.Parse(text);
        var recorded = timeline.RootElement.TryGetProperty("test", out var test) && test.TryGetProperty("sourceHash", out var hash) ? hash.GetString() : null;
        return recorded == sourceHash
            ? null
            : $"The newest recording of Testiny case {id} ({newest.FileName}) is of an older version of the test.";
    }
}
