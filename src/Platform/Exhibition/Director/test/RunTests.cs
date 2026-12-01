using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;

using _42.Platform.Exhibition.Apps.Shared.UnitTests.Stage;
using _42.Platform.Exhibition.Director.Catalog;
using _42.Platform.Exhibition.Director.Staging;
using _42.Platform.Exhibition.Director.UnitTests.Support;

using static _42.Platform.Exhibition.Director.UnitTests.Support.DirectorTestHost;

namespace _42.Platform.Exhibition.Director.UnitTests;

// A run from its start to its restore, against the fake API that writes to the stage in memory: the happy path, every
// scenario of the catalog, and what the Director does when the platform refuses, fails or stays silent.
public class RunTests
{
    private const string Kaboom = "kaboom";
    private const string NineLives = "nine-lives";
    private const string BoomDeskKey = "usg.acme.crm";
    private const string ToonDayKey = "usg.acme.hr";
    private const string RocketSkates = "exe.acme.crm.rocket-skates";
    private const string TunnelPainting = "exe.acme.crm.tunnel-painting";
    private const string LairForce = "exe.globex.crm.talent-acquisition";
    private const string PrefixPath = "tickets.prefix";
    private const string FormatPath = "tickets.numberFormat";
    private const string LivesPath = "survival.livesPerEmployee";

    // What the platform says and no visitor may read.
    private const string PlatformWords = "the anvil fell on the connection string";

    private static readonly DateTimeOffset Start = ExhibitStage.BaselineNow;

    private static readonly string[] ToonDayTenants = ["exe.acme.hr.anvil-logistics", "exe.acme.hr.rocket-skates", "exe.acme.hr.tunnel-painting"];

    public static TheoryData<string> ScenarioIds()
    {
        return new TheoryData<string>(TestCatalog.Embedded.Scenarios.Select(scenario => scenario.Id));
    }

    [Fact]
    public async Task ARun_AppliesHoldsAndRestores_AndTheStageShowsItAtEachPoint()
    {
        await using var host = await DirectorTestHost.StartAsync();
        var stage = host.Platform!.Stage;

        await host.PreparedAsync();
        var baseline = await StageSnapshot.TakeAsync(stage, Start);
        (await ReadAsync(stage, RocketSkates, PrefixPath)).ShouldBe("BOOM");

        // 201 at once, with the run in Applying
        using var response = await host.PostRunAsync(Kaboom);
        response.StatusCode.ShouldBe(HttpStatusCode.Created);

        var started = await ReadJsonAsync(response);
        var id = Text(started, "id");
        id.ShouldBe("run-0001");
        Text(started, "scenario").ShouldBe(Kaboom);
        Text(started, "state").ShouldBe(nameof(RunState.Applying));
        started["startedAt"]!.GetValue<DateTimeOffset>().ShouldBe(Start);

        // applied: both Departments of BoomDesk number their tickets KABOOM, LairForce does not
        var applied = await host.WaitForRunAsync(RunState.Applied);
        Text(applied, "state").ShouldBe(nameof(StageState.Busy));
        applied["live"]!.GetValue<bool>().ShouldBeTrue();

        var run = applied["run"]!;
        run["restoring"]!.GetValue<bool>().ShouldBeFalse();
        run["appliedAt"]!.GetValue<DateTimeOffset>().ShouldBe(Start);
        run["restoresAt"]!.GetValue<DateTimeOffset>().ShouldBe(Start.AddSeconds(60));
        run["restoredAt"].ShouldBeNull();
        run["error"].ShouldBeNull();

        var step = Step(run, 0);
        Text(step, "id").ShouldBe("prefix");
        Text(step, "state").ShouldBe(nameof(StepState.Done));
        Status(step["apply"]).ShouldBe(200);
        step["apply"]!["attempts"]!.GetValue<int>().ShouldBe(1);
        step["apply"]!["version"]!.GetValue<long>().ShouldBe(2);
        step["restore"].ShouldBeNull();

        foreach (var tenant in new[] { RocketSkates, TunnelPainting })
        {
            (await ReadAsync(stage, tenant, PrefixPath)).ShouldBe("KABOOM");
            (await ReadAsync(stage, tenant, FormatPath)).ShouldBe("KABOOM-000000");
        }

        (await ReadAsync(stage, LairForce, PrefixPath)).ShouldBe("HIRE");
        stage.GetVersion(BoomDeskKey).ShouldBe(2);

        // the hold: a second before its end nothing has moved
        host.Clock.Advance(TimeSpan.FromSeconds(59));
        await Task.Delay(150, TestContext.Current.CancellationToken);
        Text((await host.GetStageAsync())["run"], "state").ShouldBe(nameof(RunState.Applied));

        // restored: everything is as it was
        host.Clock.Advance(TimeSpan.FromSeconds(1));
        var ended = await host.WaitForEndAsync(id!);

        Text(ended, "state").ShouldBe(nameof(RunState.Restored));
        ended["restoring"]!.GetValue<bool>().ShouldBeFalse();
        ended["restoredAt"]!.GetValue<DateTimeOffset>().ShouldBe(Start.AddSeconds(60));
        Status(Step(ended, 0)["restore"]).ShouldBe(200);
        Step(ended, 0)["restore"]!["version"]!.GetValue<long>().ShouldBe(3);

        (await ReadAsync(stage, RocketSkates, PrefixPath)).ShouldBe("BOOM");
        (await ReadAsync(stage, TunnelPainting, FormatPath)).ShouldBe("BOOM-000000");
        (await StageSnapshot.TakeAsync(stage, Start)).ShouldBe(baseline);

        var after = await host.GetStageAsync();
        Text(after, "state").ShouldBe(nameof(StageState.Free));
        after["run"].ShouldBeNull();
        after["recent"]!.AsArray().Count.ShouldBe(1);
    }

    // Every scenario of the catalog, played once: the stage shows every value that its effects promise, the tenants
    // that it calls unchanged do not change, and the restore leaves the stage exactly as it was.
    [Theory]
    [MemberData(nameof(ScenarioIds))]
    public async Task EveryScenario_ShowsItsEffects_AndLeavesTheStageAsItWas(string id)
    {
        var scenario = TestCatalog.Embedded.Find(id)!;
        var effects = scenario.Steps.SelectMany(step => step.Effects).ToList();
        var untouched = effects.SelectMany(effect => effect.Unchanged).Distinct(StringComparer.Ordinal).ToList();

        await using var host = await DirectorTestHost.StartAsync();
        var stage = host.Platform!.Stage;

        await host.PreparedAsync();
        var baseline = await StageSnapshot.TakeAsync(stage, Start);
        var untouchedBefore = await ViewsAsync(stage, untouched);
        await ShouldShowAsync(stage, effects, effect => effect.Baseline, "before the run");

        var runId = await host.StartRunAsync(id);
        var applied = (await host.WaitForRunAsync(RunState.Applied))["run"]!;

        for (var index = 0; index < scenario.Steps.Count; index++)
        {
            var step = Step(applied, index);
            Text(step, "id").ShouldBe(scenario.Steps[index].Id);
            Text(step, "state").ShouldBe(nameof(StepState.Done));
            Status(step["apply"]).ShouldBe(scenario.Steps[index].Outcome == StepOutcome.Refused ? 409 : 200);
        }

        await ShouldShowAsync(stage, effects, effect => effect.Expect, "while the run is applied");
        (await ViewsAsync(stage, untouched)).ShouldBe(untouchedBefore);
        (await StageSnapshot.TakeAsync(stage, Start)).ShouldNotBe(baseline);

        host.Clock.Advance(TimeSpan.FromSeconds(scenario.HoldSeconds));
        var ended = await host.WaitForEndAsync(runId);

        Text(ended, "state").ShouldBe(nameof(RunState.Restored));
        ended["error"].ShouldBeNull();

        for (var index = 0; index < scenario.Steps.Count; index++)
        {
            var restore = Step(ended, index)["restore"];

            if (scenario.Steps[index].Outcome == StepOutcome.Refused)
            {
                restore.ShouldBeNull();
            }
            else
            {
                Status(restore).ShouldBe(200);
            }
        }

        await ShouldShowAsync(stage, effects, effect => effect.Baseline, "after the restore");
        (await StageSnapshot.TakeAsync(stage, Start)).ShouldBe(baseline);
    }

    // A stage that is off its baseline (a write of an old process that came late) is healed before the steps are
    // sent: the run starts from the values that its effects name, and ends on them.
    [Fact]
    public async Task ARun_FirstPutsItsScenarioBack()
    {
        await using var host = await DirectorTestHost.StartAsync();
        var stage = host.Platform!.Stage;
        var baseline = await StageSnapshot.TakeAsync(stage, Start);

        stage.PatchConfiguration(BoomDeskKey, Newtonsoft.Json.Linq.JArray.Parse("""[{ "op": "replace", "path": "/crm/tickets/prefix", "value": "BANG" }]"""));
        (await ReadAsync(stage, RocketSkates, PrefixPath)).ShouldBe("BANG");

        var id = await host.StartRunAsync(Kaboom);
        await host.WaitForRunAsync(RunState.Applied);

        // the restore first, then the step; the record of the run has the step only
        host.Platform.Writes.Select(write => write.BodyText).ShouldBe(
            [
                """[{"op":"replace","path":"/crm/tickets/prefix","value":"BOOM"}]""",
                """[{"op":"replace","path":"/crm/tickets/prefix","value":"KABOOM"}]""",
            ]);
        Step((await host.GetStageAsync())["run"]!, 0)["restore"].ShouldBeNull();

        host.Clock.Advance(TimeSpan.FromSeconds(60));
        await host.WaitForEndAsync(id);

        (await ReadAsync(stage, RocketSkates, PrefixPath)).ShouldBe("BOOM");
        (await StageSnapshot.TakeAsync(stage, Start)).ShouldBe(baseline);
    }

    // The stage could not be reset: no step is sent. A platform that does not answer leaves the scenario playable;
    // one that turns the restore down does not.
    [Theory]
    [InlineData(503, RunErrorView.PlatformUnavailable, true)]
    [InlineData(404, RunErrorView.StageNotReset, false)]
    public async Task ARunWhoseScenarioCannotBePutBackFirst_NeverBegins(int status, string error, bool playable)
    {
        await using var host = await DirectorTestHost.StartAsync();
        host.Platform!.When(IsRestoreOfKaboom, FakeReaction.Fail(status, message: PlatformWords));

        var id = await host.StartRunAsync(Kaboom);
        var stage = await host.AdvanceUntilAsync(current => current["run"] is null, "the run that never began left the stage");
        var ended = stage["recent"]![0]!;

        Text(ended, "id").ShouldBe(id);
        Text(ended, "state").ShouldBe(nameof(RunState.Failed));
        ended["error"]!["step"].ShouldBeNull();
        Text(ended["error"], "code").ShouldBe(error);
        ended["restoredAt"].ShouldBeNull();

        Text(Step(ended, 0), "state").ShouldBe(nameof(StepState.Pending));
        Step(ended, 0)["apply"].ShouldBeNull();
        Step(ended, 0)["restore"].ShouldBeNull();
        host.Platform.Writes.ShouldNotContain(write => write.Writes(BoomDeskKey, "KABOOM"));

        stage.ToJsonString().ShouldNotContain(PlatformWords);
        ListedScenario(await host.GetScenariosAsync(), Kaboom)["available"]!.GetValue<bool>().ShouldBe(playable);
    }

    [Fact]
    public async Task ARefusedStep_ShowsThePlatformsRefusal_AndTheRunGoesOn()
    {
        await using var host = await DirectorTestHost.StartAsync();
        var stage = host.Platform!.Stage;
        await host.PreparedAsync();

        var id = await host.StartRunAsync(NineLives);
        var run = (await host.WaitForRunAsync(RunState.Applied))["run"]!;

        // ten lives: the schema refuses, and that is what the step is there to show, in the platform's own words: its
        // sentence for every violation, then the value and what is wrong with it
        var refused = Step(run, 0);
        Text(refused, "id").ShouldBe("ten-lives");
        Text(refused, "outcome").ShouldBe(nameof(StepOutcome.Refused));
        Text(refused, "state").ShouldBe(nameof(StepState.Done));
        Status(refused["apply"]).ShouldBe(409);
        refused["apply"]!["response"]!.ToJsonString().ShouldBe(
            """{"status":409,"code":null,"message":"One or more existing configurations are not compliant with the provided schema. #/hr.survivalTracking.livesPerEmployee: NumberTooBig"}""");
        Text(refused["apply"]!["response"], "message").ShouldBe($"{FakePlatform.SchemaMessage} {FakePlatform.TooManyLives}");
        refused["apply"]!["version"].ShouldBeNull();

        // of the refusal's body, the annotation and the view stay where they are
        refused.ToJsonString().ShouldNotContain("AnnotationKey");
        refused.ToJsonString().ShouldNotContain("ViewName");

        // three lives: stored, as the second version of the document. Ten never was one.
        var accepted = Step(run, 1);
        Text(accepted, "state").ShouldBe(nameof(StepState.Done));
        Status(accepted["apply"]).ShouldBe(200);
        accepted["apply"]!["response"]!["message"].ShouldBeNull();
        accepted["apply"]!["version"]!.GetValue<long>().ShouldBe(2);

        foreach (var tenant in ToonDayTenants)
        {
            (await ReadAsync(stage, tenant, LivesPath)).ShouldBe("3");
        }

        host.Clock.Advance(TimeSpan.FromSeconds(60));
        var ended = await host.WaitForEndAsync(id);

        Text(ended, "state").ShouldBe(nameof(RunState.Restored));
        Step(ended, 0)["restore"].ShouldBeNull();
        Status(Step(ended, 1)["restore"]).ShouldBe(200);
        stage.GetVersion(ToonDayKey).ShouldBe(3);

        foreach (var tenant in ToonDayTenants)
        {
            (await ReadAsync(stage, tenant, LivesPath)).ShouldBe("9");
        }
    }

    // A view that was seeded without its schemas takes the ten lives. The run fails, the scenario is put back whole
    // (the restore of its other step covers what the refused one wrote), and it rests.
    [Fact]
    public async Task ARefusedStepThatThePlatformTakes_FailsTheRun_AndIsPutBack()
    {
        await using var host = await DirectorTestHost.StartAsync(arrange: platform => platform.EnforceSchema = false);
        var stage = host.Platform!.Stage;
        await host.PreparedAsync();
        var baseline = await StageSnapshot.TakeAsync(stage, Start);

        var id = await host.StartRunAsync(NineLives);
        var ended = await host.WaitForEndAsync(id);

        Text(ended, "state").ShouldBe(nameof(RunState.Failed));
        Text(ended["error"], "step").ShouldBe("ten-lives");
        Text(ended["error"], "code").ShouldBe(RunErrorView.StepNotRefused);
        ended["restoredAt"].ShouldNotBeNull();

        Text(Step(ended, 0), "state").ShouldBe(nameof(StepState.Failed));
        Status(Step(ended, 0)["apply"]).ShouldBe(200);
        Step(ended, 0)["apply"]!["response"]!["message"].ShouldBeNull();

        // the second step was never sent, and its restore put the nine lives back
        Text(Step(ended, 1), "state").ShouldBe(nameof(StepState.Pending));
        Step(ended, 1)["apply"].ShouldBeNull();
        Status(Step(ended, 1)["restore"]).ShouldBe(200);

        (await ReadAsync(stage, ToonDayTenants[0], LivesPath)).ShouldBe("9");
        (await StageSnapshot.TakeAsync(stage, Start)).ShouldBe(baseline);

        await ShouldRestAsync(host, NineLives);
    }

    // A write can fail after it was stored: the API answers 500 with the change committed. The failed step is
    // restored with the rest.
    [Fact]
    public async Task AStepThatFails_IsRestoredToo()
    {
        await using var host = await DirectorTestHost.StartAsync();
        var stage = host.Platform!.Stage;
        await host.PreparedAsync();
        var baseline = await StageSnapshot.TakeAsync(stage, Start);

        host.Platform.When(write => write.Writes(BoomDeskKey, "KABOOM"), FakeReaction.CommitThenFail(), times: 3);

        var id = await host.StartRunAsync(Kaboom);
        var stageAfter = await host.AdvanceUntilAsync(current => current["run"] is null, "the failed run left the stage");
        var ended = stageAfter["recent"]![0]!;

        Text(ended, "id").ShouldBe(id);
        Text(ended, "state").ShouldBe(nameof(RunState.Failed));
        Text(ended["error"], "step").ShouldBe("prefix");
        Text(ended["error"], "code").ShouldBe(RunErrorView.PlatformUnavailable);
        ended["appliedAt"].ShouldBeNull();
        ended["restoredAt"].ShouldNotBeNull();

        var step = Step(ended, 0);
        Text(step, "state").ShouldBe(nameof(StepState.Failed));
        Status(step["apply"]).ShouldBe(500);
        step["apply"]!["attempts"]!.GetValue<int>().ShouldBe(3);
        Status(step["restore"]).ShouldBe(200);

        // the change was stored (version 2) and then put back (version 3)
        stage.GetVersion(BoomDeskKey).ShouldBe(3);
        (await ReadAsync(stage, RocketSkates, PrefixPath)).ShouldBe("BOOM");
        (await StageSnapshot.TakeAsync(stage, Start)).ShouldBe(baseline);

        // a platform that did not answer is no fault of the scenario: it can be played again
        ListedScenario(await host.GetScenariosAsync(), Kaboom)["available"]!.GetValue<bool>().ShouldBeTrue();
    }

    // 0 is a connection that is cut without an answer.
    [Theory]
    [InlineData(503)]
    [InlineData(500)]
    [InlineData(429)]
    [InlineData(408)]
    [InlineData(0)]
    public async Task AWriteWithoutALastingAnswer_IsSentAgainTwice_WithABackoff(int status)
    {
        await using var host = await DirectorTestHost.StartAsync();
        await host.PreparedAsync();

        host.Platform!.When(
            write => write.Writes(BoomDeskKey, "KABOOM"),
            status == 0 ? FakeReaction.Disconnect() : FakeReaction.Fail(status, message: PlatformWords),
            times: 2);

        await host.StartRunAsync(Kaboom);

        var first = await host.WaitForStageAsync(stage => Attempts(stage, "apply") == 1, "the first attempt is recorded");
        var step = Step(first["run"]!, 0);
        Text(step, "state").ShouldBe(nameof(StepState.Sending));
        Status(step["apply"]).ShouldBe(status);
        Text(step["apply"]!["response"], "code").ShouldBe(status == 0 ? "Unreachable" : null);
        first.ToJsonString().ShouldNotContain(PlatformWords);

        // one attempt is one request: the clients of the stage have no handler that sends again on its own
        host.Platform.Writes.Count(write => write.Writes(BoomDeskKey, "KABOOM")).ShouldBe(1);

        // not before its second is over
        await Task.Delay(150, TestContext.Current.CancellationToken);
        Attempts(await host.GetStageAsync(), "apply").ShouldBe(1);

        host.Clock.Advance(TimeSpan.FromSeconds(1));
        await host.WaitForStageAsync(stage => Attempts(stage, "apply") == 2, "the second attempt is recorded");

        host.Clock.Advance(TimeSpan.FromSeconds(2));
        var applied = await host.WaitForRunAsync(RunState.Applied);

        Status(Step(applied["run"]!, 0)["apply"]).ShouldBe(200);
        Attempts(applied, "apply").ShouldBe(3);
        (await ReadAsync(host.Platform.Stage, RocketSkates, PrefixPath)).ShouldBe("KABOOM");
    }

    [Fact]
    public async Task ASlowAnswer_EndsAfterThirtySeconds_AndTheWriteIsSentAgain()
    {
        await using var host = await DirectorTestHost.StartAsync();
        await host.PreparedAsync();

        host.Platform!.When(write => write.Writes(BoomDeskKey, "KABOOM"), FakeReaction.NeverAnswer(), times: 1);

        await host.StartRunAsync(Kaboom);
        await host.WaitForWriteAsync(write => write.Writes(BoomDeskKey, "KABOOM"), "the apply of kaboom");

        host.Clock.Advance(TimeSpan.FromSeconds(29));
        await Task.Delay(150, TestContext.Current.CancellationToken);
        Step((await host.GetStageAsync())["run"]!, 0)["apply"].ShouldBeNull();

        host.Clock.Advance(TimeSpan.FromSeconds(1));
        var timedOut = await host.WaitForStageAsync(stage => Attempts(stage, "apply") == 1, "the attempt timed out");
        var record = Step(timedOut["run"]!, 0)["apply"]!;
        Status(record).ShouldBe(0);
        Text(record["response"], "code").ShouldBe("Timeout");
        record["durationMs"]!.GetValue<long>().ShouldBe(30_000);

        host.Clock.Advance(TimeSpan.FromSeconds(1));
        var applied = await host.WaitForRunAsync(RunState.Applied);

        Attempts(applied, "apply").ShouldBe(2);
        Status(Step(applied["run"]!, 0)["apply"]).ShouldBe(200);
    }

    // Any other 4xx is final: no second attempt, the scenario rests until the next start, and the stage is free for
    // the others. The words of the platform go to the log and nowhere else.
    [Theory]
    [InlineData(400, "PatchInvalid")]
    [InlineData(404, "AnnotationNotFound")]
    [InlineData(409, "AnnotationDeleted")]
    [InlineData(422, "format.rule")]
    public async Task AWriteThatThePlatformTurnsDown_FailsTheRunAtOnce_AndTheScenarioRests(int status, string errorCode)
    {
        await using var host = await DirectorTestHost.StartAsync();
        var stage = host.Platform!.Stage;
        await host.PreparedAsync();
        var baseline = await StageSnapshot.TakeAsync(stage, Start);

        host.Platform.When(write => write.Writes(BoomDeskKey, "KABOOM"), FakeReaction.Fail(status, errorCode, PlatformWords));

        var id = await host.StartRunAsync(Kaboom);
        var ended = await host.WaitForEndAsync(id);

        Text(ended, "state").ShouldBe(nameof(RunState.Failed));
        Text(ended["error"], "step").ShouldBe("prefix");
        Text(ended["error"], "code").ShouldBe(RunErrorView.StepRejected);
        ended["restoredAt"].ShouldNotBeNull();

        var step = Step(ended, 0);
        Text(step, "state").ShouldBe(nameof(StepState.Failed));
        Status(step["apply"]).ShouldBe(status);
        Text(step["apply"]!["response"], "code").ShouldBe(errorCode);
        step["apply"]!["response"]!["message"].ShouldBeNull();
        step["apply"]!["attempts"]!.GetValue<int>().ShouldBe(1);
        Status(step["restore"]).ShouldBe(200);

        host.Platform.Writes.Count(write => write.Writes(BoomDeskKey, "KABOOM")).ShouldBe(1);
        (await StageSnapshot.TakeAsync(stage, Start)).ShouldBe(baseline);

        (await host.GetStageAsync()).ToJsonString().ShouldNotContain(PlatformWords);
        host.Logs.Text.ShouldContain(PlatformWords);

        await ShouldRestAsync(host, Kaboom);
    }

    // A schema's words are shown for the step that is there to be refused, and for no other: a schema that refuses a
    // step of a scenario that should go through is a failure as any other, and its error goes to the log only.
    [Fact]
    public async Task ASchemaThatRefusesAStepThatShouldGoThrough_FailsTheRun_AndItsWordsAreNotShown()
    {
        const string SchemaError = "#/crm.tickets.prefix: StringTooLong";

        await using var host = await DirectorTestHost.StartAsync();
        await host.PreparedAsync();

        host.Platform!.When(write => write.Writes(BoomDeskKey, "KABOOM"), FakeReaction.RefuseBySchema(SchemaError));

        var id = await host.StartRunAsync(Kaboom);
        var ended = await host.WaitForEndAsync(id);

        Text(ended, "state").ShouldBe(nameof(RunState.Failed));
        Text(ended["error"], "code").ShouldBe(RunErrorView.StepRejected);

        var step = Step(ended, 0);
        Text(step, "state").ShouldBe(nameof(StepState.Failed));
        step["apply"]!["response"]!.ToJsonString().ShouldBe("""{"status":409,"code":null,"message":null}""");
        Status(step["restore"]).ShouldBe(200);

        var stage = (await host.GetStageAsync()).ToJsonString();
        stage.ShouldNotContain(SchemaError);
        stage.ShouldNotContain(FakePlatform.SchemaMessage);
        host.Logs.Text.ShouldContain($"{FakePlatform.SchemaMessage} {SchemaError}");
    }

    [Fact]
    public async Task ARestoreWithoutAnAnswer_IsSentAgainEveryFifteenSeconds_WhileTheStageStaysBusy()
    {
        await using var host = await DirectorTestHost.StartAsync();
        var stage = host.Platform!.Stage;
        await host.PreparedAsync();

        var id = await host.StartRunAsync(Kaboom);
        await host.WaitForRunAsync(RunState.Applied);

        host.Platform.When(IsRestoreOfKaboom, FakeReaction.Fail(503), times: 5);
        host.Clock.Advance(TimeSpan.FromSeconds(60));

        // at once, then a second and two seconds later
        await host.WaitForStageAsync(current => Attempts(current, "restore") == 1, "the first restore attempt");
        host.Clock.Advance(TimeSpan.FromSeconds(1));
        await host.WaitForStageAsync(current => Attempts(current, "restore") == 2, "the second restore attempt");
        host.Clock.Advance(TimeSpan.FromSeconds(2));
        var third = await host.WaitForStageAsync(current => Attempts(current, "restore") == 3, "the third restore attempt");

        // the stage stays busy with the run, which is still being put back
        Text(third, "state").ShouldBe(nameof(StageState.Busy));
        Text(third["run"], "state").ShouldBe(nameof(RunState.Restoring));
        third["run"]!["restoring"]!.GetValue<bool>().ShouldBeTrue();
        Status(Step(third["run"]!, 0)["restore"]).ShouldBe(503);

        using (var refused = await host.PostRunAsync("gravity-on"))
        {
            refused.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        }

        // then every fifteen seconds, and not a second sooner
        host.Clock.Advance(TimeSpan.FromSeconds(14));
        await Task.Delay(150, TestContext.Current.CancellationToken);
        Attempts(await host.GetStageAsync(), "restore").ShouldBe(3);

        host.Clock.Advance(TimeSpan.FromSeconds(1));
        await host.WaitForStageAsync(current => Attempts(current, "restore") == 4, "the fourth restore attempt");
        host.Clock.Advance(TimeSpan.FromSeconds(15));
        await host.WaitForStageAsync(current => Attempts(current, "restore") == 5, "the fifth restore attempt");
        (await ReadAsync(stage, RocketSkates, PrefixPath)).ShouldBe("KABOOM");

        // the sixth is answered
        host.Clock.Advance(TimeSpan.FromSeconds(15));
        var ended = await host.WaitForEndAsync(id);

        Text(ended, "state").ShouldBe(nameof(RunState.Restored));
        Step(ended, 0)["restore"]!["attempts"]!.GetValue<int>().ShouldBe(6);
        Status(Step(ended, 0)["restore"]).ShouldBe(200);
        (await ReadAsync(stage, RocketSkates, PrefixPath)).ShouldBe("BOOM");

        host.Platform.Writes.Where(IsRestoreOfKaboom).Select(write => (write.At - Start).TotalSeconds).TakeLast(6)
            .ShouldBe([60, 61, 63, 78, 93, 108]);
    }

    [Fact]
    public async Task ARestoreThatThePlatformTurnsDown_FailsTheRun_FreesTheStage_AndTheScenarioRests()
    {
        await using var host = await DirectorTestHost.StartAsync();
        await host.PreparedAsync();

        var id = await host.StartRunAsync(Kaboom);
        await host.WaitForRunAsync(RunState.Applied);

        host.Platform!.When(IsRestoreOfKaboom, FakeReaction.Fail(404, "AnnotationNotFound", PlatformWords));
        host.Clock.Advance(TimeSpan.FromSeconds(60));

        var ended = await host.WaitForEndAsync(id);

        Text(ended, "state").ShouldBe(nameof(RunState.Failed));
        Text(ended["error"], "step").ShouldBe("prefix");
        Text(ended["error"], "code").ShouldBe(RunErrorView.RestoreRejected);
        ended["restoredAt"].ShouldBeNull();
        Status(Step(ended, 0)["restore"]).ShouldBe(404);
        Step(ended, 0)["restore"]!["attempts"]!.GetValue<int>().ShouldBe(1);

        (await host.GetStageAsync()).ToJsonString().ShouldNotContain(PlatformWords);
        await ShouldRestAsync(host, Kaboom);
    }

    // 401 or 403: the machine may not write. Nothing can be played, and nothing can be put back either.
    [Theory]
    [InlineData(401, null)]
    [InlineData(403, "AccessDenied")]
    public async Task AMachineThatMayNotWrite_ClosesTheWholeStage(int status, string? errorCode)
    {
        await using var host = await DirectorTestHost.StartAsync();
        await host.PreparedAsync();

        host.Platform!.When(write => write.Writes(BoomDeskKey, "KABOOM"), FakeReaction.Fail(status, errorCode, PlatformWords));

        var id = await host.StartRunAsync(Kaboom);
        var ended = await host.WaitForEndAsync(id);

        Text(ended, "state").ShouldBe(nameof(RunState.Failed));
        Text(ended["error"], "code").ShouldBe(RunErrorView.PlatformDenied);
        Status(Step(ended, 0)["apply"]).ShouldBe(status);
        Step(ended, 0)["restore"].ShouldBeNull();
        host.Platform.Writes[^1].Writes(BoomDeskKey, "KABOOM").ShouldBeTrue("nothing is sent after the refusal");

        // the stage is free, and closed: every start is told so, whatever the scenario
        Text(await host.GetStageAsync(), "state").ShouldBe(nameof(StageState.Free));
        host.Clock.Advance(TimeSpan.FromMinutes(1));

        foreach (var scenario in new[] { Kaboom, "gravity-on" })
        {
            using var response = await host.PostRunAsync(scenario);
            response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);

            var problem = await ReadJsonAsync(response);
            Text(problem, "code").ShouldBe("PlatformUnavailable");
            problem.ToJsonString().ShouldNotContain(PlatformWords);
        }

        var scenarios = (await host.GetScenariosAsync())["scenarios"]!.AsArray();
        scenarios.ShouldAllBe(scenario => !scenario!["available"]!.GetValue<bool>() && Text(scenario, "unavailable") != null);
    }

    // What the SPA shows as the script of a run is what really went out and what really came back.
    [Fact]
    public async Task TheRecordOfAWrite_IsTheRealRequestAndAnswer_WithoutTheMachinesCredential()
    {
        await using var host = await DirectorTestHost.StartAsync();
        await host.PreparedAsync();
        host.Platform!.WriteTakes = TimeSpan.FromMilliseconds(180);

        var id = await host.StartRunAsync(Kaboom);
        var applied = await host.WaitForRunAsync(RunState.Applied);
        var record = Step(applied["run"]!, 0)["apply"]!;
        var planned = ListedScenario(await host.GetScenariosAsync(), Kaboom)["steps"]![0]!;

        // the request, from the wire: it is the call that the catalog announces
        record["request"]!.ToJsonString().ShouldBe(planned["apply"]!.ToJsonString());
        Text(record["request"], "method").ShouldBe("PATCH");
        Text(record["request"], "path").ShouldBe("/v1/fourth-wall/toons-and-tyrants/stage/configuration/usg.acme.crm");
        Text(record["request"], "contentType").ShouldBe("application/json-patch+json");
        record["request"]!["body"]!.ToJsonString().ShouldBe("""[{"op":"replace","path":"/crm/tickets/prefix","value":"KABOOM"}]""");

        var sent = host.Platform.Writes.Single(write => write.Writes(BoomDeskKey, "KABOOM"));
        sent.Method.ShouldBe("PATCH");
        sent.Path.ShouldBe("/api/v1/fourth-wall/toons-and-tyrants/stage/configuration/usg.acme.crm");
        sent.ContentType.ShouldBe("application/json-patch+json");
        sent.Authorization.ShouldBe($"ApiKey {FakePlatform.ApiKey}");

        // the answer: status, code, duration, attempts and the new version; the heal before it took its 180 ms too
        record["response"]!.ToJsonString().ShouldBe("""{"status":200,"code":null,"message":null}""");
        record["durationMs"]!.GetValue<long>().ShouldBe(180);
        record["attempts"]!.GetValue<int>().ShouldBe(1);
        record["version"]!.GetValue<long>().ShouldBe(2);
        record["at"]!.GetValue<DateTimeOffset>().ShouldBe(Start.AddMilliseconds(180));

        host.Clock.Advance(TimeSpan.FromSeconds(60));
        var ended = await host.WaitForEndAsync(id);
        Step(ended, 0)["restore"]!["request"]!.ToJsonString().ShouldBe(planned["restore"]!.ToJsonString());

        // the credential of the machine is in no answer and in no line of the log
        var everything = (await host.GetStageAsync()).ToJsonString() + (await host.GetScenariosAsync()).ToJsonString() + host.Logs.Text;
        everything.ShouldNotContain(FakePlatform.ApiKey);
        everything.ShouldNotContain("Authorization", Case.Insensitive);
        everything.ShouldNotContain("ApiKey ");
    }

    [Theory]
    [InlineData("slow-skates", "cnt.acme.rocket-skates", "PATCH", "annotations", "application/merge-patch+json", """{"Values":{"topSpeedKmh":900}}""")]
    [InlineData("west-coast", "globex.takeover.target", "PUT", "key-values", "application/json", """{"Value":"West Coast","ContentType":"text/plain"}""")]
    public async Task AnAnnotationAndAPair_GoOutAsTheCatalogSaysToo(string scenario, string key, string method, string route, string contentType, string body)
    {
        await using var host = await DirectorTestHost.StartAsync();
        await host.PreparedAsync();
        host.Platform!.ClearWrites();

        await host.StartRunAsync(scenario);
        var applied = await host.WaitForRunAsync(RunState.Applied);
        var record = Step(applied["run"]!, 0)["apply"]!;

        // the heal first, then the apply
        var sent = host.Platform.Writes[^1];
        sent.Method.ShouldBe(method);
        sent.Path.ShouldBe($"/api/v1/fourth-wall/toons-and-tyrants/stage/{route}/{key}");
        sent.ContentType.ShouldBe(contentType);
        sent.BodyText.ShouldBe(body);

        Text(record["request"], "method").ShouldBe(method);
        Text(record["request"], "path").ShouldBe($"/v1/fourth-wall/toons-and-tyrants/stage/{route}/{key}");
        Text(record["request"], "contentType").ShouldBe(contentType);
        record["request"]!["body"]!.ToJsonString().ShouldBe(body);
        Status(record).ShouldBe(200);

        // only a configuration has a version to show
        record["version"].ShouldBeNull();
    }

    private static bool IsRestoreOfKaboom(FakeWrite write)
    {
        return write.Writes(BoomDeskKey, "\"BOOM\"");
    }

    private static Task<string?> ReadAsync(ExhibitStage stage, string tenant, string path)
    {
        return StageReader.ReadAsync(stage, tenant, path, Start);
    }

    private static JsonNode Step(JsonNode run, int index)
    {
        return run["steps"]![index]!;
    }

    private static int? Status(JsonNode? record)
    {
        return record?["response"]?["status"]?.GetValue<int>();
    }

    // The attempts of the apply or the restore of the first step of the run on stage; null before the first.
    private static int? Attempts(JsonNode stage, string write)
    {
        return stage["run"]?["steps"]?[0]?[write]?["attempts"]?.GetValue<int>();
    }

    private static JsonNode ListedScenario(JsonNode scenarios, string id)
    {
        return scenarios["scenarios"]!.AsArray().Single(scenario => Text(scenario, "id") == id)!;
    }

    // The scenario is listed as unavailable and cannot be started, while another one can: the stage is free.
    private static async Task ShouldRestAsync(DirectorTestHost host, string id)
    {
        var listed = ListedScenario(await host.GetScenariosAsync(), id);
        listed["available"]!.GetValue<bool>().ShouldBeFalse();
        Text(listed, "unavailable").ShouldNotBeNullOrWhiteSpace();

        Text(await host.GetStageAsync(), "state").ShouldBe(nameof(StageState.Free));
        host.Clock.Advance(TimeSpan.FromMinutes(1));

        using (var refused = await host.PostRunAsync(id))
        {
            refused.StatusCode.ShouldBe(HttpStatusCode.Conflict);
            Text(await ReadJsonAsync(refused), "code").ShouldBe("ScenarioUnavailable");
        }

        var other = TestCatalog.Embedded.Scenarios.First(scenario => scenario.Id != id).Id;
        using var started = await host.PostRunAsync(other);
        started.StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    // What an application would show of the tenants: the resolved document and the status of each.
    private static async Task<string> ViewsAsync(ExhibitStage stage, IEnumerable<string> tenants)
    {
        var views = new List<string>();

        foreach (var tenant in tenants)
        {
            views.Add($"{tenant} {stage.GetStatus(tenant, Start)} {await stage.ResolveAsync(tenant, Start)}");
        }

        return string.Join('\n', views);
    }

    private static async Task ShouldShowAsync(ExhibitStage stage, IEnumerable<ScenarioEffect> effects, Func<ScenarioEffect, JsonElement> values, string when)
    {
        foreach (var effect in effects)
        {
            foreach (var tenant in effect.Tenants)
            {
                foreach (var value in values(effect).EnumerateObject())
                {
                    (await StageReader.ReadAsync(stage, tenant, value.Name, Start))
                        .ShouldBe(StageReader.Normalize(value.Value), $"{tenant} shows {value.Name} {when}");
                }
            }
        }
    }
}
