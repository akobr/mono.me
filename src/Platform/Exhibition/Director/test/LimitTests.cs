using System.Net;
using System.Text.Json.Nodes;

using _42.Platform.Exhibition.Director.Hosting;
using _42.Platform.Exhibition.Director.Staging;
using _42.Platform.Exhibition.Director.UnitTests.Support;

using static _42.Platform.Exhibition.Director.UnitTests.Support.DirectorTestHost;

namespace _42.Platform.Exhibition.Director.UnitTests;

// The limits on starts (Director:Limits) and their codes. Every run here is put back at once by its visitor, so the
// clock moves only where a test moves it.
public class LimitTests
{
    private const string Kaboom = "kaboom";
    private const string GravityOn = "gravity-on";

    // The clock of the tests starts at 10:00 UTC: fourteen hours to the next day.
    private const int SecondsToMidnight = 14 * 60 * 60;

    [Fact]
    public void TheDefaults_AreThoseOfTheSpec()
    {
        var limits = new DirectorLimitOptions();

        (limits.SecondsBetweenStarts, limits.RunsPerVisitorPerHour, limits.RunsPerScenarioPerDay, limits.RunsPerDay).ShouldBe((20, 10, 20, 100));
    }

    [Fact]
    public async Task TwentySecondsBetweenTwoStarts_WhoeverStartsThem()
    {
        await using var host = await DirectorTestHost.StartAsync();
        await host.PreparedAsync();

        await PlayAndPutBackAsync(host, Kaboom);

        // another visitor, another scenario: the stage itself needs the pause
        var problem = await ShouldBeLimitedAsync(host, GravityOn, "TooSoon", 20, host.Token(TestTokens.OtherVisitor));
        Text(problem, "detail").ShouldBe("The stage needs a breath between two runs.");

        host.Clock.Advance(TimeSpan.FromSeconds(19));
        await ShouldBeLimitedAsync(host, GravityOn, "TooSoon", 1);

        host.Clock.Advance(TimeSpan.FromSeconds(1));
        await PlayAndPutBackAsync(host, GravityOn);
    }

    [Fact]
    public async Task ARunsPerVisitorPerHour_CountsEachVisitorAlone_AndTheHourSlides()
    {
        await using var host = await StartAsync(("RunsPerVisitorPerHour", 2));
        await host.PreparedAsync();

        await PlayAndPutBackAsync(host, Kaboom);
        host.Clock.Advance(TimeSpan.FromMinutes(10));
        await PlayAndPutBackAsync(host, GravityOn);

        // the first start leaves the hour in fifty minutes
        await ShouldBeLimitedAsync(host, Kaboom, "VisitorLimit", 50 * 60);

        // another visitor is not held back
        await PlayAndPutBackAsync(host, Kaboom, host.Token(TestTokens.OtherVisitor));

        host.Clock.Advance(TimeSpan.FromMinutes(50));
        await PlayAndPutBackAsync(host, Kaboom);
        await ShouldBeLimitedAsync(host, GravityOn, "VisitorLimit", 10 * 60);
    }

    [Fact]
    public async Task ARunsPerScenarioPerDay_ClosesThatScenarioUntilTheNextDay()
    {
        await using var host = await StartAsync(("RunsPerScenarioPerDay", 1));
        await host.PreparedAsync();

        await PlayAndPutBackAsync(host, Kaboom);

        var problem = await ShouldBeLimitedAsync(host, Kaboom, "ScenarioLimit", SecondsToMidnight, host.Token(TestTokens.OtherVisitor));
        Text(problem, "detail").ShouldBe("This scenario has had its share of today. The others are still fresh.");

        await PlayAndPutBackAsync(host, GravityOn);

        host.Clock.Advance(TimeSpan.FromSeconds(SecondsToMidnight));
        await PlayAndPutBackAsync(host, Kaboom);
    }

    [Fact]
    public async Task ARunsPerDay_ClosesTheStageForEveryoneUntilTheNextDay()
    {
        await using var host = await StartAsync(("RunsPerDay", 2));
        await host.PreparedAsync();

        await PlayAndPutBackAsync(host, Kaboom);
        await PlayAndPutBackAsync(host, GravityOn, host.Token(TestTokens.OtherVisitor));

        var problem = await ShouldBeLimitedAsync(host, "west-coast", "DailyLimit", SecondsToMidnight, host.Token("user_03THIRD"));
        Text(problem, "detail").ShouldBe("The stage is closed for today. Even anvils need rest.");

        host.Clock.Advance(TimeSpan.FromSeconds(SecondsToMidnight - 1));
        await ShouldBeLimitedAsync(host, "west-coast", "DailyLimit", 1);

        host.Clock.Advance(TimeSpan.FromSeconds(1));
        await PlayAndPutBackAsync(host, "west-coast");
    }

    // A start that is refused is no run: it uses up nothing.
    [Fact]
    public async Task ARefusedStart_DoesNotCount()
    {
        await using var host = await StartAsync(("RunsPerDay", 2));
        await host.PreparedAsync();

        var id = await host.StartRunAsync(Kaboom);
        await host.WaitForRunAsync(RunState.Applied);

        // a busy stage says that it is busy, whatever the limits would say
        for (var attempt = 0; attempt < 3; attempt++)
        {
            using var busy = await host.PostRunAsync(GravityOn);
            busy.StatusCode.ShouldBe(HttpStatusCode.Conflict);
            Text(await ReadJsonAsync(busy), "code").ShouldBe("StageBusy");
        }

        using (var unknown = await host.PostRunAsync("no-such-scenario"))
        {
            unknown.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        }

        using (var restore = await host.PostRestoreAsync(id))
        {
            restore.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        }

        await host.WaitForEndAsync(id);

        // the second run of the day is still there
        await PlayAndPutBackAsync(host, GravityOn);
        await ShouldBeLimitedAsync(host, Kaboom, "DailyLimit", SecondsToMidnight);
    }

    [Theory]
    [InlineData("SecondsBetweenStarts", "-1")]
    [InlineData("RunsPerVisitorPerHour", "0")]
    [InlineData("RunsPerScenarioPerDay", "0")]
    [InlineData("RunsPerDay", "0")]
    public void ALimitThatMakesNoSense_StopsTheService(string limit, string value)
    {
        using var host = DirectorTestHost.Create(new Dictionary<string, string?> { [$"Director:Limits:{limit}"] = value });

        Should.Throw<Exception>(host.Start).ToString().ShouldContain($"Director:Limits:{limit}");
    }

    // The pause between two starts is off unless the test is about it.
    private static Task<DirectorTestHost> StartAsync((string Limit, int Value) limit)
    {
        return DirectorTestHost.StartAsync(new Dictionary<string, string?>
        {
            ["Director:Limits:SecondsBetweenStarts"] = "0",
            [$"Director:Limits:{limit.Limit}"] = limit.Value.ToString(System.Globalization.CultureInfo.InvariantCulture),
        });
    }

    private static async Task PlayAndPutBackAsync(DirectorTestHost host, string scenario, string? token = null)
    {
        var id = await host.StartRunAsync(scenario, token);
        await host.WaitForRunAsync(RunState.Applied);

        using var response = await host.PostRestoreAsync(id, token);
        response.StatusCode.ShouldBe(HttpStatusCode.Accepted);

        await host.WaitForEndAsync(id);
    }

    // 429 with the code, retryAfterSeconds in the body and the Retry-After header.
    private static async Task<JsonNode> ShouldBeLimitedAsync(DirectorTestHost host, string scenario, string code, int retryAfterSeconds, string? token = null)
    {
        using var response = await host.PostRunAsync(scenario, token);
        response.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");

        var problem = await ReadJsonAsync(response);
        Text(problem, "code").ShouldBe(code);
        problem["retryAfterSeconds"]!.GetValue<int>().ShouldBe(retryAfterSeconds);
        response.Headers.RetryAfter!.Delta.ShouldBe(TimeSpan.FromSeconds(retryAfterSeconds));

        return problem;
    }
}
