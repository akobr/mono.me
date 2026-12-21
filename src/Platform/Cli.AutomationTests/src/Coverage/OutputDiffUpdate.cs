using System.IO.Abstractions;
using System.Text;
using _42.Testing.UI.Automation.Runtime.Models.Diff;
using _42.Testing.UI.Automation.Runtime.Reporting;
using _42.Testing.UI.Automation.Runtime.Settings;
using _42.Testing.UI.Automation.Runtime.TUnit;

namespace _42.Platform.Cli.AutomationTests.Coverage;

// Writes output-diff.json and output-diff.md, the output diff of a recording run, for the job summary of
// Platform.Cli.AutomationTests.yml (with record): the output.json of each test that passed against its base
// (OutputDiffReport). A changed output never fails a test. Explicit: it runs only when a filter selects it, with the run
// in variables: OUTPUT_DIFF_ARTIFACTS (the run's artifacts folder), OUTPUT_DIFF_HEAD (its commit), OUTPUT_DIFF_OUTPUT
// (the folder for the two files), and the optional OUTPUT_DIFF_SINCE (the commit where the branch starts; the head
// without it) and OUTPUT_DIFF_BASE (an artifacts folder of another run as the base: no case system, git or network).
// The base is a published set of the case system of the recording profile (Reporting:CaseSystem, Testiny; UITESTS_PROFILE
// names others), read with Reporting:Testiny:ApiKey of the user secrets or UITESTS_Reporting__Testiny__ApiKey; git of
// the repository says whether its commit is on the branch's history. Without the key every test is not compared. Without
// a target no session starts, so it needs none:
// OUTPUT_DIFF_ARTIFACTS=<run>/artifacts OUTPUT_DIFF_HEAD=<commit> OUTPUT_DIFF_OUTPUT=<run> dotnet run --project src/Platform/Cli.AutomationTests/src -- --treenode-filter "/*/*/OutputDiffUpdate/*"
[Explicit]
[Category(CliCategories.Coverage)]
[Unreported]
public sealed class OutputDiffUpdate
{
    private const string DefaultProfile = "recording";

    [Test]
    public async Task WriteOutputDiff(CancellationToken cancellationToken)
    {
        var fileSystem = new FileSystem();
        var root = RepositoryRoot.Find(fileSystem) ?? throw new InvalidOperationException($"The test assembly runs outside the repository (no {RepositoryRoot.SolutionFile} above {AppContext.BaseDirectory}).");

        var report = await OutputDiffReport.RunAsync(fileSystem, ResolveCaseSystem, new GitCommitAncestry(root), Environment.GetEnvironmentVariable, cancellationToken);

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
            var name = $"{entry.Test}{(entry.Variant is null ? string.Empty : $"({entry.Variant})")}";
            var status = entry.Status == OutputDiffStatus.Changed
                ? $"{entry.Diff?.Changes.Count} change(s) against {entry.Base}"
                : $"not compared: {entry.Note}";
            summary.AppendLine($"  {name}, case {entry.Case ?? "none"}: {status}");
        }

        return summary.ToString().TrimEnd();
    }

    // The case system of the recording profile's settings, the user secrets and the test parameters, among the suite's
    // providers; asked only without OUTPUT_DIFF_BASE.
    private static CaseSystem ResolveCaseSystem()
    {
        var settings = UiAutomationSettingsLoader.Load(new UiAutomationSettingsOptions
        {
            UserSecretsAssembly = typeof(OutputDiffUpdate).Assembly,
            Profile = Environment.GetEnvironmentVariable(UiAutomationSettingsLoader.ProfileVariable) ?? DefaultProfile,
            Parameters = TestParameters.Read(),
        });

        return CaseSystem.Resolve(settings, new CliAutomationSetup());
    }
}
