using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

using _42.Platform.Exhibition.Apps.Shared.UnitTests.Stage;
using _42.Platform.Exhibition.Director.Catalog;
using _42.Platform.Exhibition.Director.Staging;
using _42.Platform.Exhibition.Shared;
using _42.Platform.Storyteller.Sdk.Credentials;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;

namespace _42.Platform.Exhibition.Director.UnitTests.Support;

// The Director in memory, as Program builds it, in front of the fake API of the platform. The clock is the test's: it
// starts at the time of the stage's fixtures and moves only when a test moves it (or the fake API, for the duration
// of a write). Run ids count up. By default the host runs as in production: tokens are required and checked against
// the key set that the fake publishes.
internal sealed class DirectorTestHost : WebApplicationFactory<Program>
{
    private const int StartAttempts = 5;

    // How long a test waits for the Director to reach a state, on the real clock.
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);

    private readonly Dictionary<string, string?> _settings;
    private readonly string _environment;
    private readonly IScenarioSource? _catalog;
    private HttpClient? _client;

    private DirectorTestHost(FakePlatform? platform, FakeTimeProvider clock, IDictionary<string, string?>? settings, string environment, IScenarioSource? catalog)
    {
        Platform = platform;
        Clock = clock;
        _environment = environment;
        _catalog = catalog;
        _settings = DefaultSettings(platform);

        // a null takes a default away, so the setting is not there at all
        foreach (var (key, value) in settings ?? new Dictionary<string, string?>())
        {
            if (value is null)
            {
                _settings.Remove(key);
            }
            else
            {
                _settings[key] = value;
            }
        }
    }

    public FakePlatform? Platform { get; }

    public FakeTimeProvider Clock { get; }

    public RecordingLoggerProvider Logs { get; } = new();

    public HttpClient Client => _client ??= CreateClient();

    // The Director with a machine, in front of a fake API of its own.
    //
    // settled (the default): the stage is prepared and free, the repeat of the preparation is behind it and so is the
    // minute for which a preparation leaves the stage live, the fake has forgotten the writes of both, and the clock
    // stands at the time of the stage's fixtures. A test can then move the clock as far as it likes without the repeat
    // starting in the middle of it.
    //
    // Not settled: the host has just started, at that same time; the stage may still be Preparing (see PreparedAsync)
    // and is live, and the repeat is due ninety seconds later.
    public static async Task<DirectorTestHost> StartAsync(
        IDictionary<string, string?>? settings = null,
        string environment = "Production",
        Action<FakePlatform>? arrange = null,
        IScenarioSource? catalog = null,
        bool settled = true)
    {
        var clock = new FakeTimeProvider(settled ? ExhibitStage.BaselineNow - StageTiming.RepeatAfterStart - StageTiming.LiveAfterWork : ExhibitStage.BaselineNow);
        var platform = await FakePlatform.StartAsync(clock);
        arrange?.Invoke(platform);

        var host = new DirectorTestHost(platform, clock, settings, environment, catalog);
        host.Start();

        if (settled)
        {
            var writes = TestCatalog.Embedded.Baseline.Count + TestCatalog.Embedded.Scenarios.Sum(scenario => scenario.Steps.Count(step => step.Write.Restore is not null));

            await host.WaitForAttemptsAsync(writes);
            await host.PreparedAsync();

            clock.Advance(StageTiming.RepeatAfterStart);
            await host.WaitForAttemptsAsync(2 * writes);
            await host.PreparedAsync();

            clock.Advance(StageTiming.LiveAfterWork);
            platform.ClearWrites();
        }

        return host;
    }

    // The Director without a platform: what the settings say and nothing else.
    public static DirectorTestHost Create(IDictionary<string, string?>? settings = null, string environment = "Production", IScenarioSource? catalog = null)
    {
        return new DirectorTestHost(null, new FakeTimeProvider(ExhibitStage.BaselineNow), settings, environment, catalog);
    }

    // Starts the service; throws what stops it.
    //
    // A host that fails at its start is disposed by the program's own thread (Run), while the factory waits for it
    // on this one. Now and then the factory then finds the host gone before it finds the failure, and throws
    // ObjectDisposedException in its place. Another start tells the real reason.
    public void Start()
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                _ = Server;
                return;
            }
            catch (ObjectDisposedException) when (attempt < StartAttempts)
            {
                // the race; once more
            }
        }
    }

    public string Token(string subject = TestTokens.Visitor, Action<JsonObject>? change = null, TestKey? key = null, string algorithm = TestTokens.Rs256)
    {
        return TestTokens.Create(Clock.GetUtcNow(), subject, change, key, algorithm);
    }

    public async Task<JsonNode> GetStageAsync()
    {
        return (await Client.GetFromJsonAsync<JsonNode>("/api/stage", TestContext.Current.CancellationToken))!;
    }

    public async Task<JsonNode> GetScenariosAsync()
    {
        return (await Client.GetFromJsonAsync<JsonNode>("/api/scenarios", TestContext.Current.CancellationToken))!;
    }

    // POST /api/runs as a visitor. token: null sends the token of the first visitor, an empty text sends no header.
    public async Task<HttpResponseMessage> PostRunAsync(string scenario, string? token = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/runs") { Content = JsonContent.Create(new { scenario }) };
        Authorize(request, token);
        return await Client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    public async Task<HttpResponseMessage> PostRestoreAsync(string runId, string? token = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/runs/{runId}/restore");
        Authorize(request, token);
        return await Client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    // Starts a run and answers its id; fails when the Director does not answer 201.
    public async Task<string> StartRunAsync(string scenario, string? token = null)
    {
        using var response = await PostRunAsync(scenario, token);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, body);
        return JsonNode.Parse(body)!["id"]!.GetValue<string>();
    }

    // Waits on the real clock until the stage is what the test asks for. The clock of the Director does not move.
    public async Task<JsonNode> WaitForStageAsync(Func<JsonNode, bool> isThere, string what)
    {
        var watch = Stopwatch.StartNew();

        while (true)
        {
            var stage = await GetStageAsync();

            if (isThere(stage))
            {
                return stage;
            }

            if (watch.Elapsed > Patience)
            {
                throw new TimeoutException($"The stage did not get there in {Patience.TotalSeconds:0} s: {what}. It is {stage.ToJsonString()}");
            }

            await Task.Delay(5, TestContext.Current.CancellationToken);
        }
    }

    // The stage has put the catalog back and is free.
    public Task<JsonNode> PreparedAsync()
    {
        return WaitForStageAsync(stage => Text(stage, "state") == nameof(StageState.Free), "prepared and free");
    }

    // The run on stage has the state.
    public Task<JsonNode> WaitForRunAsync(RunState state)
    {
        return WaitForStageAsync(stage => Text(stage["run"], "state") == state.ToString(), $"the run is {state}");
    }

    // The run has left the stage: it is the first of the recent ones. Answers the run.
    public async Task<JsonNode> WaitForEndAsync(string runId)
    {
        var stage = await WaitForStageAsync(
            stage => stage["run"] is null && Text(stage["recent"]!.AsArray().FirstOrDefault(), "id") == runId,
            $"the run {runId} ended");

        return stage["recent"]![0]!;
    }

    // A whole run: start, wait for the hold, move the clock past it, wait for the end. Answers the finished run.
    public async Task<JsonNode> PlayAsync(string scenario, string? token = null)
    {
        var id = await StartRunAsync(scenario, token);
        var applied = await WaitForRunAsync(RunState.Applied);
        var hold = applied["run"]!["restoresAt"]!.GetValue<DateTimeOffset>() - Clock.GetUtcNow();

        Clock.Advance(hold);
        return await WaitForEndAsync(id);
    }

    // Moves the clock step by step until the stage is what the test asks for: for waits of the Director whose exact
    // length the test does not care about.
    public async Task<JsonNode> AdvanceUntilAsync(Func<JsonNode, bool> isThere, string what, TimeSpan? step = null)
    {
        var watch = Stopwatch.StartNew();

        while (true)
        {
            var stage = await GetStageAsync();

            if (isThere(stage))
            {
                return stage;
            }

            if (watch.Elapsed > Patience)
            {
                throw new TimeoutException($"The stage did not get there in {Patience.TotalSeconds:0} s: {what}. It is {stage.ToJsonString()}");
            }

            await Task.Delay(20, TestContext.Current.CancellationToken);
            Clock.Advance(step ?? TimeSpan.FromSeconds(1));
        }
    }

    // Waits on the real clock until the fake API has received a write that the test looks for.
    public async Task<FakeWrite> WaitForWriteAsync(Func<FakeWrite, bool> isIt, string what)
    {
        var watch = Stopwatch.StartNew();

        while (true)
        {
            if (Platform!.Writes.FirstOrDefault(isIt) is { } write)
            {
                return write;
            }

            if (watch.Elapsed > Patience)
            {
                throw new TimeoutException($"The fake API did not receive the write in {Patience.TotalSeconds:0} s: {what}.");
            }

            await Task.Delay(5, TestContext.Current.CancellationToken);
        }
    }

    // Waits on the real clock until the stage has taken in the answers of that many attempts of a write, counted
    // from the start of the service. After it, the wait of the stage for its next attempt is fixed, so the test can
    // move the clock.
    public async Task WaitForAttemptsAsync(long attempts)
    {
        var stage = Services.GetRequiredService<StageDirector>();
        var watch = Stopwatch.StartNew();

        while (stage.Attempts < attempts)
        {
            if (watch.Elapsed > Patience)
            {
                throw new TimeoutException($"The stage made {stage.Attempts} attempts in {Patience.TotalSeconds:0} s, not {attempts}.");
            }

            await Task.Delay(5, TestContext.Current.CancellationToken);
        }
    }

    public static async Task<JsonNode> ReadJsonAsync(HttpResponseMessage response)
    {
        return JsonNode.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken))!;
    }

    public static string? Text(JsonNode? node, string member)
    {
        return node?[member]?.GetValue<string>();
    }

    // The node as one line, written as the services write: a plus stays a plus.
    public static string Compact(JsonNode? node)
    {
        return node is null ? "null" : node.ToJsonString(ExhibitionJson.Options);
    }

    // Stops the Director first, which puts a run back through the fake API, then the fake.
    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();

        if (Platform is not null)
        {
            await Platform.DisposeAsync();
        }
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(_environment);

        foreach (var (key, value) in _settings)
        {
            builder.UseSetting(key, value);
        }

        // Only the recorder: the console of a test run is for the test results.
        builder.ConfigureLogging(logging => logging.ClearProviders());

        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(Clock);

            services.RemoveAll<IRunIds>();
            services.AddSingleton<IRunIds, SequentialRunIds>();

            if (_catalog is not null)
            {
                services.RemoveAll<IScenarioSource>();
                services.AddSingleton(_catalog);
            }

            services.AddSingleton<ILoggerProvider>(Logs);
        });
    }

    // Every variable that could reach the Director from the machine of the test is set here, to a value or to
    // nothing, so a developer's own STORYTELLER_* variables never decide a test.
    private static Dictionary<string, string?> DefaultSettings(FakePlatform? platform)
    {
        var settings = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            [StorytellerVariables.ENDPOINT] = string.Empty,
            [StorytellerVariables.API_URL] = string.Empty,
            [StorytellerVariables.KEY] = string.Empty,
            [StorytellerVariables.ACTIONS_ID_TOKEN_REQUEST_URL] = string.Empty,
            [StorytellerVariables.ACTIONS_ID_TOKEN_REQUEST_TOKEN] = string.Empty,
            [StorytellerVariables.IDENTITY_ENDPOINT] = string.Empty,
            [StorytellerVariables.IDENTITY_HEADER] = string.Empty,
            ["CONTAINER_APP_NAME"] = string.Empty,
            ["KUBERNETES_SERVICE_HOST"] = string.Empty,
            ["WEBSITE_SITE_NAME"] = string.Empty,

            // The test server has no remote address: every request of a host shares one bucket of the rate limiter.
            ["Exhibition:RateLimit:ReadsPerMinute"] = "10000000",
            ["Exhibition:RateLimit:ActionsPerMinute"] = "10000000",

            ["Director:Visitors:Mode"] = "Token",
            ["Director:Visitors:Issuer"] = TestTokens.Issuer,
            ["Director:Visitors:Audiences:0"] = TestTokens.Audience,
            ["Director:Visitors:Audiences:1"] = TestTokens.SecondAudience,
            ["Director:Visitors:ClientId"] = string.Empty,
            ["Director:Visitors:JwksUri"] = "https://keys.invalid/jwks",
        };

        foreach (var variable in StorytellerVariables.Credentials)
        {
            settings[variable] = string.Empty;
        }

        if (platform is not null)
        {
            settings[StorytellerVariables.ENDPOINT] = platform.ApiUrl;
            settings[StorytellerVariables.API_KEY] = FakePlatform.ApiKey;
            settings["Director:Visitors:JwksUri"] = platform.JwksUrl;
        }

        return settings;
    }

    private void Authorize(HttpRequestMessage request, string? token)
    {
        token ??= Token();

        if (token.Length > 0)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }
    }
}
