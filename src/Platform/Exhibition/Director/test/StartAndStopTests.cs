using System.Net;

using _42.Platform.Exhibition.Apps.Shared.UnitTests.Stage;
using _42.Platform.Exhibition.Director.Staging;
using _42.Platform.Exhibition.Director.UnitTests.Support;
using _42.Platform.Storyteller;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

using Newtonsoft.Json.Linq;

using static _42.Platform.Exhibition.Director.UnitTests.Support.DirectorTestHost;

namespace _42.Platform.Exhibition.Director.UnitTests;

// The Director keeps nothing between two processes. What makes that safe: every start puts the whole catalog back,
// once more a little later, and a stop puts back the run that is on stage.
public class StartAndStopTests
{
    private const string Kaboom = "kaboom";
    private const string BoomDeskKey = "usg.acme.crm";
    private const string RocketSkates = "exe.acme.crm.rocket-skates";
    private const string DoomsdayUx = "exe.globex.social.doomsday-ux";
    private const string TakeoverTarget = "globex.takeover.target";
    private const string ClearExpiry = """{"ExpiresAt":null}""";

    private static readonly DateTimeOffset Start = ExhibitStage.BaselineNow;

    // The baseline, then one restore per step that has one: every scenario of the first catalog has exactly one.
    private static readonly string[] WritesOfAPreparation =
    [
        RocketSkates, DoomsdayUx,
        BoomDeskKey, "cnt.acme.rocket-skates", RocketSkates, "cnt.acme.anvil-logistics", "usg.acme.cad",
        "usg.acme.hr", "rst.hr", TakeoverTarget, DoomsdayUx, "sbt.acme",
    ];

    [Fact]
    public async Task TheStart_AppliesTheBaseline_ThenPutsTheWholeCatalogBack()
    {
        // what a crash in the middle of three runs would leave behind
        await using var host = await DirectorTestHost.StartAsync(arrange: Dirty, settled: false);
        var stage = host.Platform!.Stage;

        await host.PreparedAsync();

        (await StageReader.ReadAsync(stage, RocketSkates, "tickets.prefix", Start)).ShouldBe("BOOM");
        (await StageReader.ReadAsync(stage, DoomsdayUx, "countdown.title", Start)).ShouldBe("East Coast takeover");
        stage.GetStatus(RocketSkates, Start).ShouldBe(AnnotationStatus.Active);

        // the baseline: the two AppUsages of the set that expire do not expire on the stage
        foreach (var key in new[] { RocketSkates, DoomsdayUx })
        {
            stage.GetAnnotation(key)["ExpiresAt"].ShouldBeNull();
            stage.GetStatus(key, Start.AddYears(2)).ShouldBe(AnnotationStatus.Active);
        }

        // in order: the baseline first, then every scenario of the catalog, each from its last step to its first
        var writes = host.Platform.Writes;
        writes.Select(write => write.Key).ShouldBe(WritesOfAPreparation);

        // the null of the merge patch reaches the API as a null: it is what clears the date
        writes.Take(2).ShouldAllBe(write => write.Route == FakeWrite.AnnotationRoute && write.BodyText == ClearExpiry);
        writes.Take(2).ShouldAllBe(write => write.ContentType == "application/merge-patch+json");
    }

    // The same stage twice: the writes of a clean start change nothing, so they write nothing.
    [Fact]
    public async Task TheStart_OnACleanStage_ChangesNothingButTheBaseline()
    {
        await using var host = await DirectorTestHost.StartAsync(settled: false);
        var stage = host.Platform!.Stage;
        await host.PreparedAsync();

        stage.AnnotationKeys.Where(key => stage.GetVersion(key) > 0).ShouldAllBe(key => stage.GetVersion(key) == 1);
        stage.GetKeyValueVersion(TakeoverTarget).ShouldBe(1);
        stage.GetAnnotationRevision("sbt.acme").ShouldBe(1);
        stage.GetAnnotationRevision(RocketSkates).ShouldBe(2);
    }

    [Fact]
    public async Task TheStart_KeepsTrying_WhileThePlatformIsAway()
    {
        await using var host = await DirectorTestHost.StartAsync(
            arrange: platform =>
            {
                Dirty(platform);
                platform.When(_ => true, FakeReaction.Fail(503), times: 5);
            },
            settled: false);

        // three attempts at once, then every fifteen seconds; the stage waits and says so
        await host.WaitForAttemptsAsync(1);
        host.Clock.Advance(TimeSpan.FromSeconds(1));
        await host.WaitForAttemptsAsync(2);
        host.Clock.Advance(TimeSpan.FromSeconds(2));
        await host.WaitForAttemptsAsync(3);

        Text(await host.GetStageAsync(), "state").ShouldBe(nameof(StageState.Preparing));

        // not a second before its time
        host.Clock.Advance(TimeSpan.FromSeconds(14));
        await Task.Delay(150, TestContext.Current.CancellationToken);
        host.Platform!.Writes.Count.ShouldBe(3);

        host.Clock.Advance(TimeSpan.FromSeconds(1));
        await host.WaitForAttemptsAsync(4);
        host.Clock.Advance(TimeSpan.FromSeconds(15));
        await host.WaitForAttemptsAsync(5);
        Text(await host.GetStageAsync(), "state").ShouldBe(nameof(StageState.Preparing));

        // the platform is back
        host.Clock.Advance(TimeSpan.FromSeconds(15));
        await host.PreparedAsync();

        host.Platform.Writes.Take(6).ShouldAllBe(write => write.Key == RocketSkates && write.BodyText == ClearExpiry);
        host.Platform.Writes.Take(6).Select(write => (write.At - Start).TotalSeconds).ShouldBe([0, 1, 3, 18, 33, 48]);
        (await StageReader.ReadAsync(host.Platform.Stage, RocketSkates, "tickets.prefix", Start)).ShouldBe("BOOM");
    }

    // The machine of the first deployment does not exist yet, or was deleted: the platform answers 401. The stage does
    // not wait for it and is closed. The repeat of the start is the one more try.
    [Theory]
    [InlineData(401)]
    [InlineData(403)]
    public async Task AStartThatThePlatformDoesNotLetWrite_ClosesTheStage_UntilTheRepeatGoesThrough(int status)
    {
        await using var host = await DirectorTestHost.StartAsync(
            arrange: platform => platform.When(_ => true, FakeReaction.Fail(status), times: 1),
            settled: false);

        // one write, and no more: nothing is sent again, and the stage does not stay Preparing. A preparation ended,
        // so the stage is live for its minute as after any other: the rule has no exception for one that wrote nothing
        var stage = await host.PreparedAsync();
        host.Platform!.Writes.Count.ShouldBe(1);
        stage["live"]!.GetValue<bool>().ShouldBeTrue();

        using (var closed = await host.PostRunAsync(Kaboom))
        {
            closed.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);

            var problem = await ReadJsonAsync(closed);
            Text(problem, "code").ShouldBe("PlatformUnavailable");
            Text(problem, "detail").ShouldBe("The platform no longer lets the Director write, so nothing can be played.");
        }

        (await host.GetScenariosAsync())["scenarios"]!.AsArray().ShouldAllBe(scenario => !scenario!["available"]!.GetValue<bool>());

        // ninety seconds later the machine is there
        host.Clock.Advance(TimeSpan.FromSeconds(90));
        await host.WaitForWriteAsync(write => write.Number == 1 + WritesOfAPreparation.Length, "the last write of the repeat");
        await host.PreparedAsync();

        (await host.GetScenariosAsync())["scenarios"]!.AsArray().ShouldAllBe(scenario => scenario!["available"]!.GetValue<bool>());
        (await host.StartRunAsync(Kaboom)).ShouldBe("run-0001");
    }

    // At a new revision the old process may still write after the new one has prepared the stage.
    [Fact]
    public async Task TheStart_IsRepeatedOnce_NinetySecondsLater()
    {
        await using var host = await DirectorTestHost.StartAsync(settled: false);
        var stage = host.Platform!.Stage;
        await host.PreparedAsync();

        // the old process, late
        Dirty(host.Platform);
        host.Platform.ClearWrites();

        host.Clock.Advance(TimeSpan.FromSeconds(89));
        await Task.Delay(150, TestContext.Current.CancellationToken);
        host.Platform.Writes.ShouldBeEmpty();
        Text(await host.GetStageAsync(), "state").ShouldBe(nameof(StageState.Free));

        host.Clock.Advance(TimeSpan.FromSeconds(1));
        await host.WaitForWriteAsync(write => write.Number == WritesOfAPreparation.Length, "the last write of the repeat");
        await host.PreparedAsync();

        host.Platform.Writes.Select(write => write.Key).ShouldBe(WritesOfAPreparation);
        (await StageReader.ReadAsync(stage, RocketSkates, "tickets.prefix", Start)).ShouldBe("BOOM");
        (await StageReader.ReadAsync(stage, DoomsdayUx, "countdown.title", Start)).ShouldBe("East Coast takeover");

        // once: nothing more, however long the service runs
        host.Platform.ClearWrites();
        host.Clock.Advance(TimeSpan.FromHours(1));
        await Task.Delay(150, TestContext.Current.CancellationToken);
        host.Platform.Writes.ShouldBeEmpty();
    }

    [Fact]
    public async Task TheRepeat_WaitsUntilNoRunIsOnStage()
    {
        await using var host = await DirectorTestHost.StartAsync(settled: false);
        await host.PreparedAsync();

        // a run that holds from second 80 to second 140
        host.Clock.Advance(TimeSpan.FromSeconds(80));
        var id = await host.StartRunAsync(Kaboom);
        await host.WaitForRunAsync(RunState.Applied);
        host.Platform!.ClearWrites();

        // second 90: the repeat is due, and the stage is not free
        host.Clock.Advance(TimeSpan.FromSeconds(10));
        await Task.Delay(150, TestContext.Current.CancellationToken);
        host.Platform.Writes.ShouldBeEmpty();
        Text((await host.GetStageAsync())["run"], "state").ShouldBe(nameof(RunState.Applied));
        (await StageReader.ReadAsync(host.Platform.Stage, RocketSkates, "tickets.prefix", Start)).ShouldBe("KABOOM");

        // the run ends, and the repeat follows it
        host.Clock.Advance(TimeSpan.FromSeconds(50));
        await host.WaitForWriteAsync(write => write.Number == 1 + WritesOfAPreparation.Length, "the last write of the repeat");
        await host.PreparedAsync();

        Text((await host.GetStageAsync())["recent"]![0], "id").ShouldBe(id);
        host.Platform.Writes.Skip(1).Select(write => write.Key).ShouldBe(WritesOfAPreparation);
    }

    [Fact]
    public async Task TheStop_PutsBackARunThatIsHeld()
    {
        var host = await DirectorTestHost.StartAsync();
        var platform = host.Platform!;
        await host.PreparedAsync();

        await host.StartRunAsync(Kaboom);
        await host.WaitForRunAsync(RunState.Applied);
        (await StageReader.ReadAsync(platform.Stage, RocketSkates, "tickets.prefix", Start)).ShouldBe("KABOOM");
        var before = platform.Writes.Count;

        // the clock does not move: the hold has a minute left
        await host.DisposeAsync();

        (await StageReader.ReadAsync(platform.Stage, RocketSkates, "tickets.prefix", Start)).ShouldBe("BOOM");
        platform.Writes.Count.ShouldBe(before + 1);
        platform.Writes[^1].Writes(BoomDeskKey, "\"BOOM\"").ShouldBeTrue();
    }

    [Fact]
    public async Task TheStop_PutsBackARunThatIsStillApplying()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var host = await DirectorTestHost.StartAsync();
        var platform = host.Platform!;
        await host.PreparedAsync();

        // nine-lives is at its second step when the service stops
        platform.When(write => write.Writes("usg.acme.hr", ":3}"), FakeReaction.WaitFor(gate.Task), times: 1);
        await host.StartRunAsync("nine-lives");
        await host.WaitForWriteAsync(write => write.Writes("usg.acme.hr", ":3}"), "the second step of nine-lives");

        var stopping = host.DisposeAsync().AsTask();
        await Task.Delay(100, TestContext.Current.CancellationToken);
        stopping.IsCompleted.ShouldBeFalse("the stop waits for the run");

        gate.SetResult();
        await stopping;

        (await StageReader.ReadAsync(platform.Stage, "exe.acme.hr.rocket-skates", "survival.livesPerEmployee", Start)).ShouldBe("9");
        platform.Writes[^1].Writes("usg.acme.hr", ":9}").ShouldBeTrue();
    }

    [Fact]
    public async Task TheStop_PutsBackARunWhoseRestoreIsStillTried()
    {
        var host = await DirectorTestHost.StartAsync();
        var platform = host.Platform!;
        await host.PreparedAsync();

        var id = await host.StartRunAsync(Kaboom);
        await host.WaitForRunAsync(RunState.Applied);

        // the restore gets no answer three times and waits for its next turn, fifteen seconds away
        platform.When(write => write.Writes(BoomDeskKey, "\"BOOM\""), FakeReaction.Fail(503), times: 3);
        using (var response = await host.PostRestoreAsync(id))
        {
            response.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        }

        await host.AdvanceUntilAsync(stage => stage["run"]?["steps"]?[0]?["restore"]?["attempts"]?.GetValue<int>() == 3, "three restore attempts");
        (await StageReader.ReadAsync(platform.Stage, RocketSkates, "tickets.prefix", Start)).ShouldBe("KABOOM");

        // the stop does not sit out the wait on its own: the test moves the clock as time would
        var stopping = host.DisposeAsync().AsTask();
        await Task.Delay(100, TestContext.Current.CancellationToken);
        host.Clock.Advance(TimeSpan.FromSeconds(15));
        await stopping;

        (await StageReader.ReadAsync(platform.Stage, RocketSkates, "tickets.prefix", Start)).ShouldBe("BOOM");
    }

    [Fact]
    public async Task OnceTheServiceIsStopping_NoRunStarts()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var host = await DirectorTestHost.StartAsync();

        // a run on stage whose restore the platform answers late: the stop has to wait for it
        await host.StartRunAsync(Kaboom);
        await host.WaitForRunAsync(RunState.Applied);
        host.Platform!.When(write => write.Writes(BoomDeskKey, "\"BOOM\""), FakeReaction.WaitFor(gate.Task), times: 1);

        // the signal of the host: the service stops, and the run is put back at once
        host.Services.GetRequiredService<IHostApplicationLifetime>().StopApplication();
        await host.WaitForWriteAsync(write => write.Writes(BoomDeskKey, "\"BOOM\""), "the restore of the stop");

        using (var response = await host.PostRunAsync("gravity-on"))
        {
            response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);

            var problem = await ReadJsonAsync(response);
            Text(problem, "code").ShouldBe("PlatformUnavailable");
            Text(problem, "detail").ShouldBe("The Director is leaving the stage. Try again in a moment.");
        }

        host.Platform.Writes.ShouldNotContain(write => write.Key == "usg.acme.cad");
        gate.SetResult();
    }

    // What three runs that were cut off would leave on the stage: a configuration, a pair and an annotation.
    private static void Dirty(FakePlatform platform)
    {
        platform.Stage.PatchConfiguration(BoomDeskKey, new JArray(new JObject { ["op"] = "replace", ["path"] = "/crm/tickets/prefix", ["value"] = "KABOOM" }));
        platform.Stage.SetKeyValue(TakeoverTarget, "West Coast");
        platform.Stage.PatchAnnotation(RocketSkates, new JObject { ["IsDisabled"] = true });
    }
}
