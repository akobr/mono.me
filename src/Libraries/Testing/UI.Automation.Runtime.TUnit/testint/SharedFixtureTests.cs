using _42.Testing.UI.Automation.Runtime.TUnit.IntegrationTests.Samples;
using TUnit.Core;

namespace _42.Testing.UI.Automation.Runtime.TUnit.IntegrationTests;

// The base class of a shared fixture in the real engine: each test runs the samples in a child process (ChildRun) and
// reads what the run wrote. It is also the check that an upgrade of TUnit keeps what the design relies on: one set-up
// per key and run, a failure cached for every test that reads the fixture, and ids without a hash.
public sealed class SharedFixtureTests
{
    private const string Assembly = "42.Testing.UI.Automation.Runtime.TUnit.IntegrationTests";

    private const string Samples = "_42.Testing.UI.Automation.Runtime.TUnit.IntegrationTests.Samples";

    private const string Target = "http://localhost:1";

    [Test]
    public async Task TwoClassesWithOneKey_ShareOneSetUp_AndEveryTestPasses()
    {
        var run = await ChildRun.StartAsync("shared", "/*/*/(SharedSampleA|SharedSampleB)/*", withTarget: true);

        await Assert.That(run.ExitCode).IsEqualTo(0).Because(run.Output);
        var results = run.ReadResults().Results;
        await Assert.That(results.Select(result => $"{result.Test.Id} {result.Outcome} {result.Attempt}").Order(StringComparer.Ordinal)).IsEquivalentTo(new[]
        {
            $"{Id(nameof(SharedSampleA), nameof(SharedSampleA.Reads))} Passed 1",
            $"{Id(nameof(SharedSampleA), nameof(SharedSampleA.ReadsAgain))} Passed 1",
            $"{Id(nameof(SharedSampleB), nameof(SharedSampleB.Reads))} Passed 1",
        }).Because(run.Output);

        // The fixture's own folder, once, by the rule of a test's folder; its scope is not reported.
        await Assert.That(run.Exists("Samples.SlowFixture", SlowFixture.SharedKey, "set-up.txt")).IsTrue().Because(string.Join("\n", run.Folders()));
        await Assert.That(run.Folders().Where(folder => folder.StartsWith("Samples.SlowFixture/", StringComparison.Ordinal))).IsEquivalentTo(new[] { $"Samples.SlowFixture/{SlowFixture.SharedKey}" });
        await Assert.That(results.Any(result => result.Test.ClassName.EndsWith(nameof(SlowFixture), StringComparison.Ordinal))).IsFalse();

        var plan = run.ReadPlan();
        await Assert.That(plan.Tests.Select(test => $"{test.Id} {string.Join(",", test.Fixtures ?? [])}")).IsEquivalentTo(new[]
        {
            $"{Id(nameof(SharedSampleA), nameof(SharedSampleA.Reads))} {SlowFixture.SharedKey}",
            $"{Id(nameof(SharedSampleA), nameof(SharedSampleA.ReadsAgain))} {SlowFixture.SharedKey}",
            $"{Id(nameof(SharedSampleB), nameof(SharedSampleB.Reads))} {SlowFixture.SharedKey}",
        });
    }

    // Execution:Retries is 1, and a retry would fail at once with the same exception: each test fails once.
    [Test]
    public async Task ASetUpThatThrows_FailsEachTestThatReadsIt_WithItsMessage_AtTheFirstAttempt()
    {
        var run = await ChildRun.StartAsync("broken", "/*/*/BrokenSample/*", withTarget: true);

        await Assert.That(run.ExitCode).IsNotEqualTo(0).Because(run.Output);
        var folder = run.PathOf("Samples.BrokenFixture", BrokenFixture.SharedKey);
        var message = $"The shared fixture '{BrokenFixture.SharedKey}' ({nameof(BrokenFixture)}) was not set up on {Target}: InvalidOperationException: {BrokenFixture.Failure} Every test that reads it fails with this message, and a retry does not set it up again. Its broken.txt are in {folder}.";
        var results = run.ReadResults().Results;
        await Assert.That(results.Select(result => $"{result.Test.Id} {result.Outcome} {result.Attempt}").Order(StringComparer.Ordinal)).IsEquivalentTo(new[]
        {
            $"{Id(nameof(BrokenSample), nameof(BrokenSample.One))} Failed 1",
            $"{Id(nameof(BrokenSample), nameof(BrokenSample.Two))} Failed 1",
        }).Because(run.Output);
        foreach (var result in results)
        {
            await Assert.That(result.Failure?.Message).IsEqualTo(message);
        }

        await Assert.That(run.Exists("Samples.BrokenFixture", BrokenFixture.SharedKey, "broken.txt")).IsTrue().Because(string.Join("\n", run.Folders()));
        await Assert.That(run.Folders().Any(path => path.Contains("attempt-", StringComparison.Ordinal))).IsFalse().Because(string.Join("\n", run.Folders()));
    }

    [Test]
    public async Task ASetUpWhoseRoleNoUserHas_BlocksEachTestThatReadsIt()
    {
        var run = await ChildRun.StartAsync("nobody", "/*/*/NobodySample/*", withTarget: true);

        var result = run.ReadResults().Results.Single();
        await Assert.That(result.Outcome).IsEqualTo(TestOutcome.Blocked).Because(run.Output);
        await Assert.That(result.Attempt).IsEqualTo(1);
        await Assert.That(result.Failure?.Message).StartsWith($"The shared fixture '{NobodyFixture.SharedKey}' ({nameof(NobodyFixture)}) was not set up on {Target}: UserLeaseException: No user of Users:Pool has ");
    }

    // Without a target the session does not start: no fixture is set up, every test skips itself, and the plan still
    // lists the fixtures.
    [Test]
    public async Task WithoutATarget_EveryTestIsSkipped_AndNoFixtureIsSetUp()
    {
        var run = await ChildRun.StartAsync("no-target", "/*/*/(SharedSampleA|SharedSampleB|BrokenSample|NobodySample)/*", withTarget: false);

        await Assert.That(run.ExitCode).IsEqualTo(0).Because(run.Output);
        await Assert.That(run.Output).Contains("skipped: 6").Because(run.Output);
        await Assert.That(run.Output).Contains("succeeded: 0");
        await Assert.That(run.Folders()).IsEmpty();
        await Assert.That(run.Exists("results.jsonl")).IsFalse();

        var plan = run.ReadPlan();
        await Assert.That(plan.Tests.Select(test => $"{test.Id} {string.Join(",", test.Fixtures ?? [])}")).IsEquivalentTo(new[]
        {
            $"{Id(nameof(BrokenSample), nameof(BrokenSample.One))} {BrokenFixture.SharedKey}",
            $"{Id(nameof(BrokenSample), nameof(BrokenSample.Two))} {BrokenFixture.SharedKey}",
            $"{Id(nameof(NobodySample), nameof(NobodySample.One))} {NobodyFixture.SharedKey}",
            $"{Id(nameof(SharedSampleA), nameof(SharedSampleA.Reads))} {SlowFixture.SharedKey}",
            $"{Id(nameof(SharedSampleA), nameof(SharedSampleA.ReadsAgain))} {SlowFixture.SharedKey}",
            $"{Id(nameof(SharedSampleB), nameof(SharedSampleB.Reads))} {SlowFixture.SharedKey}",
        });
    }

    // <assembly>/<class>/<method>, without the hash of a test that runs as several instances.
    private static string Id(string sample, string method)
    {
        return $"{Assembly}/{Samples}.{sample}/{method}";
    }
}
