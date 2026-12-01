using System.IO.Abstractions;
using System.Text.Json;
using System.Text.Json.Nodes;

using _42.Platform.Exhibition.Apps.Shared.UnitTests.Stage;
using _42.Platform.Exhibition.Director.UnitTests.Support;
using _42.Platform.Exhibition.Shared;

namespace _42.Platform.Exhibition.Director.UnitTests;

// The two fixtures of the SPA's mock that the Director owns (spec 5.7). They are its real answers, so the mock cannot
// part from the Director unnoticed: a test fails when a committed file is not what the Director answers now, and
// EXHIBITION_WRITE_FIXTURES=1 writes the files instead (build again before the next compare, which reads the copy in
// the output folder).
//
// Everything in them is fixed: the clock starts at 2026-12-01T10:00:00Z, run ids count up, and every write takes 180
// ms on that clock.
public class MockFixtureTests
{
    private const string OutputFolder = "Fixtures/ui";
    private const string SourceFolder = "src/Platform/Exhibition/ui/src/app/mock/fixtures";

    private static readonly TimeSpan WriteTakes = TimeSpan.FromMilliseconds(180);

    // GET /api/scenarios of a Director that can play: every scenario is available.
    [Fact]
    public async Task Scenarios_IsTheAnswerOfTheDirector()
    {
        await using var host = await DirectorTestHost.StartAsync();

        var answer = await host.Client.GetStringAsync("/api/scenarios", TestContext.Current.CancellationToken);

        var document = JsonNode.Parse(answer)!;
        document["now"]!.GetValue<string>().ShouldBe("2026-12-01T10:00:00Z");
        document["scenarios"]!.AsArray().Count.ShouldBe(10);
        document["scenarios"]!.AsArray().ShouldAllBe(scenario => scenario!["available"]!.GetValue<bool>());

        Verify("scenarios.json", answer);
    }

    // GET /api/stage right after one run of kaboom was put back: the stage is free, and the run is the first of the
    // recent ones, with the record of both writes.
    [Fact]
    public async Task Stage_IsTheAnswerOfTheDirector_AfterOneRunOfKaboom()
    {
        await using var host = await DirectorTestHost.StartAsync();
        host.Platform!.WriteTakes = WriteTakes;

        await host.PlayAsync("kaboom");
        var answer = await host.Client.GetStringAsync("/api/stage", TestContext.Current.CancellationToken);

        // what the fixture is meant to show, said once in words
        var stage = JsonNode.Parse(answer)!;
        stage["state"]!.GetValue<string>().ShouldBe("Free");
        stage["live"]!.GetValue<bool>().ShouldBeTrue();
        stage["run"].ShouldBeNull();
        stage["now"]!.GetValue<string>().ShouldBe("2026-12-01T10:01:00.540Z");

        var run = stage["recent"]!.AsArray().ShouldHaveSingleItem()!;
        run["id"]!.GetValue<string>().ShouldBe("run-0001");
        run["state"]!.GetValue<string>().ShouldBe("Restored");
        run["startedAt"]!.GetValue<string>().ShouldBe("2026-12-01T10:00:00Z");
        run["appliedAt"]!.GetValue<string>().ShouldBe("2026-12-01T10:00:00.360Z");
        run["restoresAt"]!.GetValue<string>().ShouldBe("2026-12-01T10:01:00.360Z");
        run["restoredAt"]!.GetValue<string>().ShouldBe("2026-12-01T10:01:00.540Z");
        run["steps"]![0]!["apply"]!["durationMs"]!.GetValue<long>().ShouldBe(180);
        run["steps"]![0]!["restore"]!["version"]!.GetValue<long>().ShouldBe(3);

        Verify("stage.json", answer);
    }

    // The answer as the service wrote it, laid out for a file that people read and git compares.
    private static void Verify(string fileName, string answer)
    {
        var content = JsonSerializer.Serialize(JsonNode.Parse(answer), ExhibitionJson.Indented) + "\n";

        FixtureFiles.Verify(new FileSystem(), $"{OutputFolder}/{fileName}", $"{SourceFolder}/{fileName}", content).ShouldBeNull();
    }
}
