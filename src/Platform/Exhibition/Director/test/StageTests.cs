using System.Net;

using _42.Platform.Exhibition.Director.Staging;
using _42.Platform.Exhibition.Director.UnitTests.Support;

using static _42.Platform.Exhibition.Director.UnitTests.Support.DirectorTestHost;

namespace _42.Platform.Exhibition.Director.UnitTests;

// The stage as everyone sees it: Preparing, Free or Busy, what a start is told while it is not free, how long it is
// live (while a run or a preparation holds it, and a minute after), which runs it remembers, and who may put a run
// back before its time.
public class StageTests
{
    private const string Kaboom = "kaboom";

    // The limits of the Director are not the subject here.
    private static readonly Dictionary<string, string?> NoWaitBetweenStarts = new() { ["Director:Limits:SecondsBetweenStarts"] = "0" };

    [Fact]
    public async Task ABusyStage_RefusesAStart_AndSaysWhatIsOnStage()
    {
        await using var host = await DirectorTestHost.StartAsync();
        await host.PreparedAsync();

        var id = await host.StartRunAsync(Kaboom);
        await host.WaitForRunAsync(RunState.Applied);

        using var response = await host.PostRunAsync("gravity-on", host.Token(TestTokens.OtherVisitor));
        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");

        var problem = await ReadJsonAsync(response);
        Text(problem, "code").ShouldBe("StageBusy");
        problem["status"]!.GetValue<int>().ShouldBe(409);
        Text(problem, "detail").ShouldBe("Another scenario is on stage. One anvil at a time.");

        // the stage itself, as GET /api/stage answers it: the visitor sees which scenario plays and when it ends
        var stage = problem["stage"]!;
        Text(stage, "state").ShouldBe(nameof(StageState.Busy));
        Text(stage["run"], "id").ShouldBe(id);
        Text(stage["run"], "scenario").ShouldBe(Kaboom);
        Text(stage["run"], "state").ShouldBe(nameof(RunState.Applied));
        stage["run"]!["restoresAt"].ShouldNotBeNull();
        stage["now"].ShouldNotBeNull();

        // the refused start changed nothing
        host.Platform!.Writes.ShouldNotContain(write => write.Key == "usg.acme.cad");
    }

    [Fact]
    public async Task APreparingStage_ServesTheCatalog_AndRefusesAStart()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        // the first write of the preparation waits: the platform is slow to wake up
        await using var host = await DirectorTestHost.StartAsync(
            arrange: platform => platform.When(_ => true, FakeReaction.WaitFor(gate.Task), times: 1),
            settled: false);

        // live already: the applications read fast, so they show soon what the preparation puts back
        var stage = await host.GetStageAsync();
        Text(stage, "state").ShouldBe(nameof(StageState.Preparing));
        stage["live"]!.GetValue<bool>().ShouldBeTrue();
        stage["run"].ShouldBeNull();

        var scenarios = (await host.GetScenariosAsync())["scenarios"]!.AsArray();
        scenarios.Count.ShouldBe(10);
        scenarios.ShouldAllBe(scenario => scenario!["available"]!.GetValue<bool>());

        using (var response = await host.PostRunAsync(Kaboom))
        {
            response.StatusCode.ShouldBe(HttpStatusCode.Conflict);

            var problem = await ReadJsonAsync(response);
            Text(problem, "code").ShouldBe("StageBusy");
            Text(problem, "detail").ShouldBe("The stage is still being set. Give it a moment.");
            Text(problem["stage"], "state").ShouldBe(nameof(StageState.Preparing));
        }

        gate.SetResult();
        await host.PreparedAsync();

        (await host.StartRunAsync(Kaboom)).ShouldBe("run-0001");
    }

    [Fact]
    public async Task TheStage_IsLive_FromTheStartOfARunUntilAMinuteAfterItEnded()
    {
        await using var host = await DirectorTestHost.StartAsync();

        // the preparations of the start and their minute are behind the stage
        (await host.PreparedAsync())["live"]!.GetValue<bool>().ShouldBeFalse();

        await host.StartRunAsync(Kaboom);
        (await host.GetStageAsync())["live"]!.GetValue<bool>().ShouldBeTrue();

        var applied = await host.WaitForRunAsync(RunState.Applied);
        applied["live"]!.GetValue<bool>().ShouldBeTrue();

        host.Clock.Advance(TimeSpan.FromSeconds(60));
        var ended = await host.WaitForStageAsync(stage => stage["run"] is null, "the run ended");
        ended["live"]!.GetValue<bool>().ShouldBeTrue();

        // the applications still read fast, so they see the restore soon
        host.Clock.Advance(TimeSpan.FromSeconds(59));
        (await host.GetStageAsync())["live"]!.GetValue<bool>().ShouldBeTrue();

        host.Clock.Advance(TimeSpan.FromSeconds(1));
        (await host.GetStageAsync())["live"]!.GetValue<bool>().ShouldBeFalse();
    }

    // Found against a real platform: with a stage that was live only for a run, the applications showed what a start
    // of the Director had put back up to half a minute late, at their idle pace.
    [Fact]
    public async Task TheStage_IsLive_WhileItIsPrepared_AndUntilAMinuteAfter()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        // the first write of the preparation waits, and the clock moves meanwhile
        await using var host = await DirectorTestHost.StartAsync(
            arrange: platform => platform.When(_ => true, FakeReaction.WaitFor(gate.Task), times: 1),
            settled: false);

        (await IsLiveAsync(host, StageState.Preparing)).ShouldBeTrue();

        host.Clock.Advance(TimeSpan.FromSeconds(20));
        (await IsLiveAsync(host, StageState.Preparing)).ShouldBeTrue();

        // the minute counts from the end of the preparation, not from the start of the service
        gate.SetResult();
        (await host.PreparedAsync())["live"]!.GetValue<bool>().ShouldBeTrue();

        host.Clock.Advance(TimeSpan.FromSeconds(59));
        (await IsLiveAsync(host, StageState.Free)).ShouldBeTrue();

        host.Clock.Advance(TimeSpan.FromSeconds(1));
        (await IsLiveAsync(host, StageState.Free)).ShouldBeFalse();
    }

    // The repeat of the preparation writes too: it puts back what an old process wrote late.
    [Fact]
    public async Task TheStage_IsLive_WhileThePreparationIsRepeated_AndUntilAMinuteAfter()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        await using var host = await DirectorTestHost.StartAsync(settled: false);
        await host.PreparedAsync();

        // second 89: the minute after the first preparation is over
        host.Clock.Advance(TimeSpan.FromSeconds(89));
        (await IsLiveAsync(host, StageState.Free)).ShouldBeFalse();

        // second 90: the repeat, whose first write waits
        host.Platform!.When(_ => true, FakeReaction.WaitFor(gate.Task), times: 1);
        host.Clock.Advance(TimeSpan.FromSeconds(1));
        (await host.WaitForStageAsync(stage => Text(stage, "state") == nameof(StageState.Preparing), "the repeat of the preparation"))["live"]!.GetValue<bool>().ShouldBeTrue();

        gate.SetResult();
        (await host.PreparedAsync())["live"]!.GetValue<bool>().ShouldBeTrue();

        host.Clock.Advance(TimeSpan.FromSeconds(59));
        (await IsLiveAsync(host, StageState.Free)).ShouldBeTrue();

        host.Clock.Advance(TimeSpan.FromSeconds(1));
        (await IsLiveAsync(host, StageState.Free)).ShouldBeFalse();
    }

    // A run that ends within the minute of a preparation starts the minute anew.
    [Fact]
    public async Task ARunAfterAPreparation_KeepsTheStageLive_UntilAMinuteAfterTheRun()
    {
        await using var host = await DirectorTestHost.StartAsync(settled: false);
        (await host.PreparedAsync())["live"]!.GetValue<bool>().ShouldBeTrue();

        // a run starts at second 30 and is put back at once, so its minute ends at second 90
        host.Clock.Advance(TimeSpan.FromSeconds(30));
        var id = await host.StartRunAsync(Kaboom);
        await host.WaitForRunAsync(RunState.Applied);

        using (var response = await host.PostRestoreAsync(id))
        {
            response.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        }

        await host.WaitForEndAsync(id);

        // second 60: the minute of the preparation is over, the minute of the run is not
        host.Clock.Advance(TimeSpan.FromSeconds(30));
        (await IsLiveAsync(host, StageState.Free)).ShouldBeTrue();

        host.Clock.Advance(TimeSpan.FromSeconds(29));
        (await IsLiveAsync(host, StageState.Free)).ShouldBeTrue();
    }

    // A Director without a machine prepares nothing, so nothing makes its stage live.
    [Fact]
    public async Task WithoutAMachine_TheStageIsNeverLive()
    {
        using var host = DirectorTestHost.Create();

        (await IsLiveAsync(host, StageState.Free)).ShouldBeFalse();

        host.Clock.Advance(TimeSpan.FromSeconds(90));
        (await IsLiveAsync(host, StageState.Free)).ShouldBeFalse();
    }

    [Fact]
    public async Task TheStage_RemembersTheLastFiveRuns_TheNewestFirst()
    {
        await using var host = await DirectorTestHost.StartAsync(NoWaitBetweenStarts);
        await host.PreparedAsync();

        var scenarios = new[] { "kaboom", "slow-skates", "contract-over", "gravity-on", "more-leave", "west-coast" };

        foreach (var scenario in scenarios)
        {
            Text(await host.PlayAsync(scenario), "scenario").ShouldBe(scenario);
        }

        var stage = await host.GetStageAsync();
        var recent = stage["recent"]!.AsArray();

        recent.Select(run => Text(run, "id")).ShouldBe(["run-0006", "run-0005", "run-0004", "run-0003", "run-0002"]);
        recent.Select(run => Text(run, "scenario")).ShouldBe(scenarios.Reverse().Take(5));
        recent.ShouldAllBe(run => Text(run, "state") == nameof(RunState.Restored));
        stage["run"].ShouldBeNull();
    }

    [Fact]
    public async Task TheVisitorWhoStartedARun_PutsItBackBeforeItsTime()
    {
        await using var host = await DirectorTestHost.StartAsync();
        await host.PreparedAsync();

        var id = await host.StartRunAsync(Kaboom);
        await host.WaitForRunAsync(RunState.Applied);

        using var response = await host.PostRestoreAsync(id);
        response.StatusCode.ShouldBe(HttpStatusCode.Accepted);

        var run = await ReadJsonAsync(response);
        Text(run, "id").ShouldBe(id);
        Text(run, "state").ShouldBe(nameof(RunState.Restoring));
        run["restoring"]!.GetValue<bool>().ShouldBeTrue();

        // the clock has not moved: the hold of a minute was cut short
        var ended = await host.WaitForEndAsync(id);
        Text(ended, "state").ShouldBe(nameof(RunState.Restored));
        ended["restoredAt"]!.GetValue<DateTimeOffset>().ShouldBe(host.Clock.GetUtcNow());
        ended["restoredAt"]!.GetValue<DateTimeOffset>().ShouldBeLessThan(ended["restoresAt"]!.GetValue<DateTimeOffset>());
        host.Platform!.Stage.GetVersion("usg.acme.crm").ShouldBe(3);
    }

    [Fact]
    public async Task AnotherVisitor_CannotPutTheRunBack()
    {
        await using var host = await DirectorTestHost.StartAsync();
        await host.PreparedAsync();

        var id = await host.StartRunAsync(Kaboom);
        await host.WaitForRunAsync(RunState.Applied);

        using (var response = await host.PostRestoreAsync(id, host.Token(TestTokens.OtherVisitor)))
        {
            response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
            Text(await ReadJsonAsync(response), "code").ShouldBe("NotYours");
        }

        // nobody at all
        using (var response = await host.PostRestoreAsync(id, token: string.Empty))
        {
            response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        }

        Text((await host.GetStageAsync())["run"], "state").ShouldBe(nameof(RunState.Applied));

        // whose run it is, is in no answer: the stage does not say it
        (await host.GetStageAsync()).ToJsonString().ShouldNotContain(TestTokens.Visitor);
    }

    [Fact]
    public async Task ARunThatIsNotHeldOnStage_CannotBePutBack()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        await using var host = await DirectorTestHost.StartAsync(NoWaitBetweenStarts);
        await host.PreparedAsync();

        // still applying: the write of the step waits
        host.Platform!.When(write => write.Writes("usg.acme.crm", "KABOOM"), FakeReaction.WaitFor(gate.Task), times: 1);
        var id = await host.StartRunAsync(Kaboom);
        await ShouldNotBeAppliedAsync(host, id);

        // being put back already
        gate.SetResult();
        await host.WaitForRunAsync(RunState.Applied);
        host.Platform.When(write => write.Writes("usg.acme.crm", "\"BOOM\""), FakeReaction.Fail(503), times: 1);

        using (var first = await host.PostRestoreAsync(id))
        {
            first.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        }

        await ShouldNotBeAppliedAsync(host, id);

        // over
        await host.WaitForStageAsync(stage => stage["run"]?["steps"]?[0]?["restore"]?["attempts"]?.GetValue<int>() == 1, "the first restore attempt");
        host.Clock.Advance(TimeSpan.FromSeconds(1));
        await host.WaitForEndAsync(id);
        await ShouldNotBeAppliedAsync(host, id);

        // never was
        await ShouldNotBeAppliedAsync(host, "run-9999");
    }

    // Whether the stage says that it is live, in the state that the test takes it to be in.
    private static async Task<bool> IsLiveAsync(DirectorTestHost host, StageState state)
    {
        var stage = await host.GetStageAsync();

        Text(stage, "state").ShouldBe(state.ToString());
        return stage["live"]!.GetValue<bool>();
    }

    private static async Task ShouldNotBeAppliedAsync(DirectorTestHost host, string runId)
    {
        using var response = await host.PostRestoreAsync(runId);
        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        Text(await ReadJsonAsync(response), "code").ShouldBe("RunNotApplied");
    }
}
