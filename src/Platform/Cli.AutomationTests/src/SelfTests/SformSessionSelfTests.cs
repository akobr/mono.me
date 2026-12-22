using _42.Platform.Cli.Automation.Running;
using _42.Testing.UI.Automation.Runtime.Models;

namespace _42.Platform.Cli.AutomationTests.SelfTests;

// The runs of sform as machines in a scope that is no CliTest (SformSession, the runner of a journey), with the built
// sform, a real session and scope (SelfTestScope) and a stub of the API that no run reaches: each run is attached as
// sform-<n>.txt and observed in output.json, each has a new empty home, the clean-up removes the homes, and the working
// directory goes after a pass and stays after a failure with the list of its files.
[Category(CliCategories.SelfTest)]
public sealed class SformSessionSelfTests
{
    [Test]
    public async Task ARun_IsAttached_AndObserved()
    {
        await using var api = new StubApi(_ => StubResponse.NotFound);
        await using var run = await SelfTestScope.StartAsync(api.Url, nameof(ARun_IsAttached_AndObserved));
        var sform = new SformSession(run.Scope, api.Url, "SformSessionSelfTests.Run", CancellationToken.None);

        (await sform.RunAsync(SelfTestScope.MachineOf(api.Url, "default"), "--version")).ShouldSucceed();
        await sform.CleanUpAsync(passed: true);
        var observations = OutputModelFile.Read(await run.EndAsync()).Steps.Single().Observations;

        await Assert.That(run.FileSystem.File.Exists(run.FileSystem.Path.Combine(run.Artifacts, "sform-1.txt"))).IsTrue();
        await Assert.That(observations.Select(observation => observation.Key)).IsEquivalentTo(new[] { "sform --version" });
        await Assert.That(observations["sform --version"]!["kind"]!.GetValue<string>()).IsEqualTo("command");
        await Assert.That(observations["sform --version"]!["exitCode"]!.GetValue<int>()).IsEqualTo(0);
    }

    [Test]
    public async Task TwoRunsOfAMachine_HaveTwoHomes_ThatTheCleanUpRemoves()
    {
        await using var api = new StubApi(_ => StubResponse.NotFound);
        await using var run = await SelfTestScope.StartAsync(api.Url, nameof(TwoRunsOfAMachine_HaveTwoHomes_ThatTheCleanUpRemoves));
        var sform = new SformSession(run.Scope, api.Url, "SformSessionSelfTests.Homes", CancellationToken.None);
        var machine = SelfTestScope.MachineOf(api.Url, "default");

        var first = (await sform.RunAsync(machine, "--version")).ShouldSucceed();
        var second = (await sform.RunAsync(machine, "--version")).ShouldSucceed();

        await Assert.That(second.Home).IsNotEqualTo(first.Home);
        await Assert.That(run.FileSystem.Directory.Exists(first.Home)).IsTrue();
        await Assert.That(run.FileSystem.Directory.Exists(second.Home)).IsTrue();
        await Assert.That(second.WorkingDirectory).IsEqualTo(first.WorkingDirectory);
        await Assert.That(first.WorkingDirectory).IsEqualTo(sform.WorkingDirectory);

        await sform.CleanUpAsync(passed: true);

        await Assert.That(run.FileSystem.Directory.Exists(first.Home)).IsFalse();
        await Assert.That(run.FileSystem.Directory.Exists(second.Home)).IsFalse();
    }

    [Test]
    public async Task TheWorkingDirectory_IsRemovedAfterAPass()
    {
        await using var api = new StubApi(_ => StubResponse.NotFound);
        await using var run = await SelfTestScope.StartAsync(api.Url, nameof(TheWorkingDirectory_IsRemovedAfterAPass));
        var sform = new SformSession(run.Scope, api.Url, "SformSessionSelfTests.Pass", CancellationToken.None);
        var directory = sform.WorkingDirectory;
        await run.FileSystem.File.WriteAllTextAsync(run.FileSystem.Path.Combine(directory, "first.json"), "{}");

        await sform.CleanUpAsync(passed: true);

        await Assert.That(run.FileSystem.Directory.Exists(directory)).IsFalse();
        await Assert.That(run.FileSystem.File.Exists(run.FileSystem.Path.Combine(run.Artifacts, "work-files.txt"))).IsFalse();
    }

    [Test]
    public async Task TheWorkingDirectory_IsKeptAfterAFailure_WithTheListOfItsFiles()
    {
        await using var api = new StubApi(_ => StubResponse.NotFound);
        await using var run = await SelfTestScope.StartAsync(api.Url, nameof(TheWorkingDirectory_IsKeptAfterAFailure_WithTheListOfItsFiles));
        var sform = new SformSession(run.Scope, api.Url, "SformSessionSelfTests.Failure", CancellationToken.None);
        var directory = sform.WorkingDirectory;
        await run.FileSystem.File.WriteAllTextAsync(run.FileSystem.Path.Combine(directory, "first.json"), """{ "secret": "never listed" }""");

        await sform.CleanUpAsync(passed: false);

        await Assert.That(run.FileSystem.Directory.Exists(directory)).IsTrue();
        var listing = await run.FileSystem.File.ReadAllTextAsync(run.FileSystem.Path.Combine(run.Artifacts, "work-files.txt"));
        await Assert.That(listing).Contains("first.json (");
        await Assert.That(listing).DoesNotContain("never listed");
    }
}
