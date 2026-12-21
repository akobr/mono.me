using System.IO.Abstractions;
using System.Text;
using _42.Testing.UI.Automation.Runtime.Models.Diff;
using _42.Testing.UI.Automation.Runtime.TUnit;

namespace _42.Platform.UI.Admin.AutomationTests.Narration;

// Writes output-diff.json and output-diff.md, the output diff of a recording run, for the recording script
// (scripts/Record-Tests.ps1): the output.json of each test that passed against its base (OutputDiffReport). A changed
// output never fails a test. Explicit: it runs only when a filter selects it, with the run in variables:
// OUTPUT_DIFF_ARTIFACTS (the run's artifacts folder), OUTPUT_DIFF_HEAD (its commit), OUTPUT_DIFF_OUTPUT (the folder for
// the two files), and the optional OUTPUT_DIFF_SINCE (the commit where the branch starts; the head without it) and
// OUTPUT_DIFF_BASE (an artifacts folder of another run as the base: no case system, git or network). The base is a
// published set of the case system of the recording profile's settings (ToolSettings), read with its key of the user
// secrets or of UITESTS_Reporting__Testiny__ApiKey; git of the repository says whether its commit is on the branch's
// history. Without the key every test is not compared.
[Explicit]
[Category(PlatformCategories.Narration)]
[Unreported]
public sealed class OutputDiffUpdate
{
    [Test]
    public async Task WriteOutputDiff(CancellationToken cancellationToken)
    {
        var fileSystem = new FileSystem();
        var repository = NarrationTests.FindRepository(fileSystem) ?? throw new InvalidOperationException("The test assembly runs outside the repository.");

        var report = await OutputDiffReport.RunAsync(
            fileSystem,
            () => ToolSettings.ResolveCaseSystem(ToolSettings.Load()),
            new GitCommitAncestry(repository),
            Environment.GetEnvironmentVariable,
            cancellationToken);

        Console.WriteLine(Summary(report));
        await Assert.That(report.Tests.Count).IsGreaterThanOrEqualTo(0);
    }

    // The count of each status, then a line for each test that changed or was not compared, with its base or its note.
    internal static string Summary(OutputDiffReport report)
    {
        ArgumentNullException.ThrowIfNull(report);

        int Count(OutputDiffStatus status) => report.Tests.Count(entry => entry.Status == status);

        var summary = new StringBuilder();
        summary.Append($"The output of {report.Tests.Count} test(s) of {report.Head}: {Count(OutputDiffStatus.Same)} same, {Count(OutputDiffStatus.Changed)} changed, ");
        summary.AppendLine($"{Count(OutputDiffStatus.New)} new, {Count(OutputDiffStatus.Unread)} not compared.");
        foreach (var entry in report.Tests.Where(entry => entry.Status is OutputDiffStatus.Changed or OutputDiffStatus.Unread))
        {
            var name = $"{entry.Test}{(entry.Variant is null ? string.Empty : $"({entry.Variant})")}{(entry.Layout is null ? string.Empty : $", {entry.Layout}")}";
            var status = entry.Status == OutputDiffStatus.Changed
                ? $"{entry.Diff?.Changes.Count} change(s) against {entry.Base}"
                : $"not compared: {entry.Note}";
            summary.AppendLine($"  {name}, case {entry.Case ?? "none"}: {status}");
        }

        return summary.ToString().TrimEnd();
    }
}
