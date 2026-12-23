using _42.Testing.UI.Automation.Runtime.TUnit.IntegrationTests.Samples;
using _42.Testing.UI.Automation.Runtime.Users;
using TUnit.Core;

namespace _42.Testing.UI.Automation.Runtime.TUnit.IntegrationTests;

// A failure with a registered secret in its text, in the real engine: one child run of the samples with every report TUnit
// writes. It is also the check that an upgrade of TUnit still runs [MaskedFailures] after a test's own executor and prints
// nothing but the text of the exception it gets.
public sealed class MaskedFailuresTests
{
    private const string Filter = $"/*/*/({nameof(SecretSample)}|{nameof(SecretCleanUpSample)}|{nameof(RetriedCleanUpSample)}|{nameof(HookAndCleanUpSample)}|{nameof(PlainSample)})/*";

    // What the attempt that decided a test shows, in every report.
    private static readonly string[] MaskedMessages =
    [
        "The page shows ***.",
        "The dialog holds ***.",
        "The page did not copy ***.",
        "The request of *** was cancelled.",
        "Authorization: ApiKey ***",
        "No user signs in with ***.",
        "The key *** exists already.",
        $"{OwnExecutor.Name}: ***.",
        "The row of *** has no date.",
        "The time was over with *** on the page.",
        "No machine has ***.",
        "The machine of *** was not deleted.",
        "The date of *** is none.",
    ];

    private static readonly Lazy<Task<ChildRun>> Run = new(() => ChildRun.StartAsync("masked", Filter, withTarget: true, withReports: true));

    [Test]
    public async Task TheSecret_IsInNoReport_AndInNoFileOfTheRun()
    {
        var run = await Run.Value;

        foreach (var (name, text) in await run.ReadReportsAsync())
        {
            await Assert.That(text.Contains(SecretSample.Secret, StringComparison.Ordinal)).IsFalse().Because($"the secret is in {name}");
        }

        await Assert.That(await run.FilesWithAsync(SecretSample.Secret)).IsEmpty();
    }

    // Any 12 characters of it: a report shows only a part of a long text that was compared.
    [Test]
    public async Task NoPartOfASecret_IsInAReport()
    {
        var run = await Run.Value;
        var parts = Enumerable.Range(0, SecretSample.LongSecret.Length - 11).Select(start => SecretSample.LongSecret.Substring(start, 12)).ToArray();

        var reports = await run.ReadReportsAsync();
        await Assert.That(reports["console"]).Contains($"failed {nameof(SecretSample.AsACutComparison)}");
        foreach (var (name, text) in reports)
        {
            await Assert.That(parts.Where(part => text.Contains(part, StringComparison.Ordinal))).IsEmpty().Because($"a part of the secret is in {name}");
        }
    }

    [Test]
    [Arguments("console")]
    [Arguments("trx")]
    [Arguments("html")]
    [Arguments("json")]
    [Arguments("results")]
    public async Task EachReport_ShowsEveryFailureWithoutTheSecret(string report)
    {
        var run = await Run.Value;

        var text = (await run.ReadReportsAsync())[report];
        await Assert.That(MaskedMessages.Where(message => !text.Contains(message, StringComparison.Ordinal))).IsEmpty();
    }

    // The summary shows one failure of each kind, and every reason of a skip.
    [Test]
    public async Task TheJobSummary_ShowsTheFailuresWithoutTheSecret()
    {
        var run = await Run.Value;

        var summary = (await run.ReadReportsAsync())["summary"];
        await Assert.That(summary).Contains("shown without its secrets)");
        await Assert.That(summary).Contains("The page did not copy ***.");
        await Assert.That(summary).Contains("No machine has ***.");
    }

    // The reports with every attempt show the masked failure of the one that was retried too.
    [Test]
    [Arguments("html")]
    [Arguments("json")]
    public async Task TheFailureOfARetriedAttempt_IsShownWithoutTheSecret(string report)
    {
        var run = await Run.Value;

        await Assert.That((await run.ReadReportsAsync())[report]).Contains("The first attempt saw ***.");
    }

    // Execution:Retries is 1. The outcome, the number of the attempt that decided and the type of the failure are those of
    // the exception that was thrown, also with a retry rule of the project, which reads the type. An attempt that the
    // adapter takes for one that runs again, and TUnit does not, has no result at all.
    [Test]
    public async Task TheOutcome_TheAttempts_AndTheTypeOfTheFailure_AreThoseOfTheOriginal()
    {
        var run = await Run.Value;

        await Assert.That(run.ExitCode).IsNotEqualTo(0).Because(run.Output);
        var results = run.ReadResults().Results.Select(result => $"{Sample(result.Test.ClassName)}.{result.Test.MethodName} {result.Outcome} {result.Attempt} {result.Failure?.ExceptionType ?? "-"}");
        await Assert.That(results).IsEquivalentTo(new[]
        {
            $"HookAndCleanUpSample.AsADataConflict Failed 1 {typeof(DataConflictException)}",
            $"HookAndCleanUpSample.WithASecret Failed 2 {typeof(FormatException)}",
            $"HookAndCleanUpSample.WithoutASecret Failed 2 {typeof(FormatException)}",
            $"PlainSample.Fails Failed 2 {typeof(FormatException)}",
            "PlainSample.IsSkipped Skipped 1 -",
            $"RetriedCleanUpSample.OfARuleThatDoesNotRetry Failed 1 {typeof(InvalidOperationException)}",
            $"RetriedCleanUpSample.WithASecret Failed 2 {typeof(FormatException)}",
            $"RetriedCleanUpSample.WithoutASecret Failed 2 {typeof(FormatException)}",
            $"SecretCleanUpSample.AfterAFailedBody Failed 2 {typeof(InvalidOperationException)}",
            $"SecretCleanUpSample.AfterAPassedBody Failed 2 {typeof(InvalidOperationException)}",
            $"SecretSample.AfterItsTime Failed 2 {typeof(TimeoutException)}",
            $"SecretSample.AsABlockingFailure Blocked 2 {typeof(UserLeaseException)}",
            $"SecretSample.AsACancellation Failed 2 {typeof(OperationCanceledException)}",
            $"SecretSample.AsACutComparison Failed 2 {typeof(global::TUnit.Assertions.Exceptions.AssertionException)}",
            $"SecretSample.AsADataConflict Failed 1 {typeof(DataConflictException)}",
            $"SecretSample.AsAnAssertion Failed 2 {typeof(global::TUnit.Assertions.Exceptions.AssertionException)}",
            "SecretSample.AsASkip Skipped 1 -",
            $"SecretSample.AsATimeout Failed 2 {typeof(TimeoutException)}",
            "SecretSample.AtTheFirstAttempt Passed 2 -",
            $"SecretSample.FromAnInnerException Failed 2 {typeof(InvalidOperationException)}",
            $"SecretSample.FromTheBody Failed 2 {typeof(InvalidOperationException)}",
            $"SecretSample.WithARetryRuleOfItsOwn Failed 2 {typeof(FormatException)}",
            $"SecretSample.WithAnExecutorOfItsOwn Failed 2 {typeof(InvalidOperationException)}",
        });
    }

    // An exception without a secret is the one that was thrown: its type, its inner exception, and a stack trace that starts
    // in the test. A skip without one keeps its reason.
    [Test]
    public async Task AFailureWithoutASecret_IsShownAsItWasThrown()
    {
        var run = await Run.Value;
        var reports = await run.ReadReportsAsync();

        await Assert.That(reports["console"]).Contains($"{nameof(FormatException)}: {PlainSample.Failure}");
        await Assert.That(reports["console"]).Contains(PlainSample.InnerFailure);
        await Assert.That(reports["console"]).Contains($"skipped {nameof(PlainSample.IsSkipped)}");
        await Assert.That(reports["trx"]).Contains(PlainSample.Reason);

        var failure = run.ReadResults().Results.Single(result => result.Test.MethodName == nameof(PlainSample.Fails)).Failure;
        await Assert.That(failure?.Message).IsEqualTo(PlainSample.Failure);
        await Assert.That(failure?.StackTrace).Contains($"{nameof(PlainSample)}.{nameof(PlainSample.Fails)}()");
        await Assert.That(failure?.StackTrace).DoesNotContain("shown without its secrets");
        await Assert.That(FailureOf(reports["console"], nameof(PlainSample.Fails))).DoesNotContain("shown without its secrets");
    }

    // The name of a sample from its full class name.
    private static string Sample(string className)
    {
        return className[(className.LastIndexOf('.') + 1)..];
    }

    // The lines of the console about one failed test: from its own to the next test's.
    private static string FailureOf(string console, string method)
    {
        var lines = console.ReplaceLineEndings("\n").Split('\n').SkipWhile(line => !line.StartsWith($"failed {method} ", StringComparison.Ordinal)).ToArray();
        return string.Join("\n", lines.Take(1).Concat(lines.Skip(1).TakeWhile(line => line.StartsWith(' '))));
    }
}
