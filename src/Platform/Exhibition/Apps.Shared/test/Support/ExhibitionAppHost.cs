using System;
using System.Collections.Generic;
using System.IO.Abstractions;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;
using _42.Platform.Exhibition.Apps.Shared.UnitTests.Stage;
using _42.Platform.Storyteller.Sdk.Configuring;
using _42.Platform.Storyteller.Sdk.Credentials;
using _42.Platform.Storyteller.Sdk.Resilience;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;

namespace _42.Platform.Exhibition.Apps.Shared.UnitTests.Support;

// An application of the exhibition in memory, with its world: the stage of the data set behind a fake Storyteller API
// on a real port, a fake Director, a clock that a test moves, and a log that a test reads. The application is the real
// one: its own Program through WebApplicationFactory, with the platform's libraries pointed at the fake API by options
// in code, as a host may do.
internal sealed class ExhibitionAppHost : IAsyncDisposable
{
    // A moment longer than both idle intervals: after it the next request reads the directory and every
    // configuration again.
    public static readonly TimeSpan PastIdle = TimeSpan.FromSeconds(61);

    // A moment longer than both live intervals.
    public static readonly TimeSpan PastLive = TimeSpan.FromSeconds(6);

    private const string SessionHeader = "X-Exhibition-Session";

    private readonly IAsyncDisposable _application;

    private ExhibitionAppHost(IAsyncDisposable application, IServiceProvider services, HttpClient client, World world)
    {
        _application = application;
        Services = services;
        Client = client;
        Platform = world.Platform;
        Director = world.Director;
        Clock = world.Clock;
        Logs = world.Logs;
    }

    public FakeStoryteller Platform { get; }

    public ExhibitStage Stage => Platform.Stage;

    public FakeDirector Director { get; }

    // Starts at ExhibitStage.BaselineNow. The service, the fake API and the stage's bindings read it.
    public FakeTimeProvider Clock { get; }

    public RecordedLogs Logs { get; }

    public HttpClient Client { get; }

    public IServiceProvider Services { get; }

    // The service of an application through its own Program. solution: its Solution, as crm. A service that refuses
    // to start throws here what stopped it.
    public static async Task<ExhibitionAppHost> StartAsync<TProgram>(string solution, Action<ExhibitionAppHostOptions>? configure = null)
        where TProgram : class
    {
        var options = Configure(configure);
        var world = await World.CreateAsync(solution, options);

        var factory = new WebApplicationFactory<TProgram>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(options.Environment);

            // Settings of the host: they reach the service as arguments, so they win over its files and environment.
            foreach (var (key, value) in world.Settings)
            {
                builder.UseSetting(key, value);
            }

            builder.ConfigureTestServices(services => world.ConfigureServices(services, options));
        });

        try
        {
            return new ExhibitionAppHost(factory, factory.Services, factory.CreateClient(), world);
        }
        catch
        {
            await factory.DisposeAsync();
            await world.Platform.DisposeAsync();
            throw;
        }
    }

    // A service that is built here, for an application without a Program of its own: add registers it on the builder
    // (AddExhibitionApp), use maps it (UseExhibitionApp).
    public static async Task<ExhibitionAppHost> StartAsync(string solution, Action<WebApplicationBuilder> add, Action<WebApplication> use, Action<ExhibitionAppHostOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(add);
        ArgumentNullException.ThrowIfNull(use);

        var options = Configure(configure);
        var world = await World.CreateAsync(solution, options);

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = options.Environment });

        if (options.RealServer)
        {
            builder.WebHost.UseUrls("http://127.0.0.1:0");
        }
        else
        {
            builder.WebHost.UseTestServer();
        }

        builder.Configuration.AddInMemoryCollection(world.Settings);
        add(builder);
        world.ConfigureServices(builder.Services, options);

        var application = builder.Build();

        try
        {
            use(application);
            await application.StartAsync();

            // On a real port the client goes straight to it, whatever proxy the machine has.
            var client = options.RealServer
                ? new HttpClient(new SocketsHttpHandler { UseProxy = false }) { BaseAddress = new Uri(application.Urls.Single()) }
                : application.GetTestClient();

            return new ExhibitionAppHost(application, application.Services, client, world);
        }
        catch
        {
            await application.DisposeAsync();
            await world.Platform.DisposeAsync();
            throw;
        }
    }

    // GET, with the session of a visitor when one is given.
    public Task<HostAnswer> GetAsync(string path, Guid? session = null)
    {
        return SendAsync(new HttpRequestMessage(HttpMethod.Get, path), session?.ToString());
    }

    // POST with a JSON body, or without a body for null.
    public Task<HostAnswer> PostAsync(string path, object? body, Guid? session)
    {
        return PostAsync(path, body, session?.ToString());
    }

    // The same with the session header as it is written, for a header that is no GUID.
    public Task<HostAnswer> PostAsync(string path, object? body, string? session)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path);

        if (body is not null)
        {
            request.Content = JsonContent.Create(body, body.GetType());
        }

        return SendAsync(request, session);
    }

    public async Task<HostAnswer> SendAsync(HttpRequestMessage request, string? session = null)
    {
        using (request)
        {
            if (session is not null)
            {
                request.Headers.TryAddWithoutValidation(SessionHeader, session);
            }

            using var response = await Client.SendAsync(request);
            var text = await response.Content.ReadAsStringAsync();

            return new HostAnswer(response.StatusCode, text, Parse(text), response.Content.Headers.ContentType?.MediaType);
        }
    }

    // The tenants of GET /api/tenants, which must answer 200.
    public async Task<IReadOnlyList<JsonElement>> TenantsAsync(Guid? session = null)
    {
        var answer = await GetAsync("/api/tenants", session);

        if ((int)answer.Status != 200)
        {
            throw new InvalidOperationException($"GET /api/tenants answered {(int)answer.Status}: {answer.Text}");
        }

        return [.. answer.Json.GetProperty("tenants").EnumerateArray()];
    }

    // One tenant of GET /api/tenants by its key.
    public async Task<JsonElement> TenantAsync(string key, Guid? session = null)
    {
        var tenants = await TenantsAsync(session);
        var tenant = tenants.FirstOrDefault(item => item.GetProperty("key").GetString() == key);

        return tenant.ValueKind == JsonValueKind.Object
            ? tenant
            : throw new InvalidOperationException($"GET /api/tenants has no tenant '{key}'.");
    }

    // Moves the clock, so the next request finds its snapshots due.
    public void Advance(TimeSpan time)
    {
        Clock.Advance(time);
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await _application.DisposeAsync();
        await Platform.DisposeAsync();
        Director.Dispose();
    }

    private static ExhibitionAppHostOptions Configure(Action<ExhibitionAppHostOptions>? configure)
    {
        var options = new ExhibitionAppHostOptions();
        configure?.Invoke(options);
        return options;
    }

    private static JsonElement Parse(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return default;
        }

        try
        {
            using var document = JsonDocument.Parse(text);
            return document.RootElement.Clone();
        }
        catch (JsonException)
        {
            return default;
        }
    }

    // What surrounds the service, made before it starts.
    private sealed class World
    {
        // A credential in code, so no STORYTELLER_* variable of the machine that runs the tests decides one. The
        // fake API takes any.
        private const string ApiKey = "2s.exhibition-test.secret";

        private World(FakeStoryteller platform, FakeTimeProvider clock, Dictionary<string, string?> settings)
        {
            Platform = platform;
            Clock = clock;
            Settings = settings;
        }

        public FakeStoryteller Platform { get; }

        public FakeDirector Director { get; } = new();

        public FakeTimeProvider Clock { get; }

        public RecordedLogs Logs { get; } = new();

        public Dictionary<string, string?> Settings { get; }

        public static async Task<World> CreateAsync(string solution, ExhibitionAppHostOptions options)
        {
            var fileSystem = new FileSystem();
            var stage = ExhibitStage.Load(fileSystem);

            if (options.Baseline)
            {
                ScenarioCatalog.Load(fileSystem).ApplyBaseline(stage);
            }

            options.Stage?.Invoke(stage);

            var clock = new FakeTimeProvider(ExhibitStage.BaselineNow);
            var platform = await FakeStoryteller.StartAsync(stage, clock);

            var settings = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
            {
                // Empty counts as not set, and hides a variable of the machine that runs the tests.
                [StorytellerVariables.ENDPOINT] = options.Endpoint ? platform.Endpoint : string.Empty,
                [StorytellerVariables.API_URL] = string.Empty,
                [StorytellerVariables.KEY] = options.Key ?? $"@{stage.Organization}.{stage.Project}.{stage.View}.rst.{solution}",

                // The test server has no client address, so every request of a host shares one bucket of the limiter.
                ["Exhibition:RateLimit:ReadsPerMinute"] = "1000000",
                ["Exhibition:RateLimit:ActionsPerMinute"] = "1000000",
                ["Exhibition:Director:Url"] = options.Director ? FakeDirector.Address : string.Empty,
            };

            foreach (var (key, value) in options.Settings)
            {
                settings[key] = value;
            }

            return new World(platform, clock, settings);
        }

        // After the application's own registrations, as the services of a test are.
        public void ConfigureServices(IServiceCollection services, ExhibitionAppHostOptions options)
        {
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(Clock);

            services.RemoveAll<ILoggerProvider>();
            services.AddSingleton<ILoggerProvider>(Logs);

            // The library reaches the fake API at once and once: no proxy of the machine, no retries, and a circuit
            // that a few failed reads of a test do not open.
            services.Configure<StorytellerConfigurationOptions>(storyteller =>
            {
                storyteller.Credential = StorytellerCredential.FromApiKey(ApiKey);
                storyteller.ConfigurePrimaryHandler = handler => handler.UseProxy = false;
                storyteller.Resilience = new StorytellerResilienceOptions { MaxRetryAttempts = 0, BaseDelay = TimeSpan.Zero, MinimumThroughput = 1000 };
            });

            services.AddHttpClient(StageWatch.ClientName).ConfigurePrimaryHttpMessageHandler(() => Director);

            options.Services?.Invoke(services);
        }
    }
}
