using System.Net;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace _42.Platform.Exhibition.Shared.UnitTests.Support;

// A service of the exhibition in memory: the real pipeline of AddExhibitionService and UseExhibitionService on a test
// server, with a few endpoints as a service has them. The limits are small, so a test reaches them in a few calls.
internal sealed class ExhibitionTestHost : IAsyncDisposable
{
    public const string Origin = "https://exhibition.test";
    public const int Reads = 5;
    public const int Actions = 2;

    // What an endpoint throws, and what no answer may carry.
    public const string ExceptionText = "the anvil fell on the connection string";

    // The address of the ingress, which is neither loopback nor a known proxy.
    public static readonly IPAddress Ingress = IPAddress.Parse("10.0.0.5");

    private readonly WebApplication _app;

    private ExhibitionTestHost(WebApplication app, RecordingLoggerProvider logs, HttpClient client)
    {
        _app = app;
        Logs = logs;
        Client = client;
    }

    public HttpClient Client { get; }

    public RecordingLoggerProvider Logs { get; }

    public IServiceProvider Services => _app.Services;

    // How often the endpoint POST /api/things ran.
    public int Posts => _app.Services.GetRequiredService<PostCounter>().Count;

    // origins: null is the one origin of the tests, an empty list is a service without any.
    // smallLimits: false leaves the limits to their defaults.
    // behindIngress: every connection comes from the ingress's address, as in a Container App.
    // twice: both extension methods are called a second time, as a service does that builds on a library that calls them.
    // pipeline: the service's own middleware and endpoints, after UseExhibitionService.
    // realServer: Kestrel on a free port of the loopback instead of the test server, so a request has a connection.
    public static async Task<ExhibitionTestHost> StartAsync(
        IReadOnlyList<string>? origins = null,
        IDictionary<string, string?>? settings = null,
        Action<ExhibitionServiceOptions>? configure = null,
        string environment = "Production",
        Action<IServiceCollection>? services = null,
        string? solution = "rst.test",
        bool smallLimits = true,
        bool behindIngress = false,
        bool twice = false,
        Action<WebApplication>? pipeline = null,
        bool realServer = false,
        string[]? args = null)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = environment, Args = args });

        if (realServer)
        {
            builder.WebHost.UseUrls("http://127.0.0.1:0");
        }
        else
        {
            builder.WebHost.UseTestServer();
        }

        builder.Configuration.AddInMemoryCollection(Settings(origins ?? [Origin], smallLimits, settings));

        // Only the recorder: the console of a test run is for the test results.
        var logs = new RecordingLoggerProvider();
        builder.Logging.ClearProviders();
        builder.Logging.AddProvider(logs);
        builder.Services.AddSingleton<PostCounter>();

        if (behindIngress)
        {
            builder.Services.AddSingleton<IStartupFilter>(new ConnectionAddressFilter(Ingress));
        }

        services?.Invoke(builder.Services);
        builder.AddExhibitionService(configure ?? (options => options.ServiceName = "test"));

        if (twice)
        {
            builder.AddExhibitionService();
        }

        var app = builder.Build();
        app.UseExhibitionService();

        if (twice)
        {
            app.UseExhibitionService();
        }

        pipeline?.Invoke(app);
        app.MapExhibitionRoot(solution: solution);
        MapEndpoints(app);

        try
        {
            await app.StartAsync();
        }
        catch
        {
            // A service that refuses to start, which some tests ask for.
            await app.DisposeAsync();
            throw;
        }

        return new ExhibitionTestHost(app, logs, realServer ? new HttpClient { BaseAddress = new Uri(app.Urls.First()) } : app.GetTestClient());
    }

    // Sends the request and tells only how it ended.
    public async Task<HttpStatusCode> StatusOfAsync(HttpRequestMessage request)
    {
        using (request)
        {
            using var response = await Client.SendAsync(request);
            return response.StatusCode;
        }
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await _app.DisposeAsync();
    }

    private static void MapEndpoints(WebApplication app)
    {
        app.MapGet("/api/address", (HttpContext context) => Results.Text(ClientAddress.Of(context)));
        app.MapGet("/api/things", () => Sample.Create());
        app.MapPost("/api/things", (SampleRequest request, PostCounter counter) =>
        {
            counter.Increment();
            return Results.Ok(request);
        });

        app.MapGet("/api/boom", string () => throw new InvalidOperationException(ExceptionText));
        app.MapGet("/api/too-large", string () => throw new BadHttpRequestException(ExceptionText, StatusCodes.Status413PayloadTooLarge));
        app.MapGet("/api/free", () => "free").DisableRateLimiting();
        app.MapGet("/api/bare/{status:int}", (int status) => Results.StatusCode(status));

        app.MapGet("/api/too-soon", () => ExhibitionProblem.TooManyRequests("TooSoon", "Give the stage a moment.", TimeSpan.FromSeconds(11.2)));
        app.MapGet("/api/busy", () => ExhibitionProblem.Result(
            StatusCodes.Status409Conflict,
            "StageBusy",
            "Another scenario is on stage.",
            new Dictionary<string, object?> { ["stage"] = Sample.Create() }));
    }

    private static Dictionary<string, string?> Settings(IReadOnlyList<string> origins, bool smallLimits, IDictionary<string, string?>? settings)
    {
        var all = new Dictionary<string, string?>();

        if (smallLimits)
        {
            all["Exhibition:RateLimit:ReadsPerMinute"] = $"{Reads}";
            all["Exhibition:RateLimit:ActionsPerMinute"] = $"{Actions}";
        }

        for (var index = 0; index < origins.Count; index++)
        {
            all[$"Exhibition:Cors:AllowedOrigins:{index}"] = origins[index];
        }

        foreach (var (key, value) in settings ?? new Dictionary<string, string?>())
        {
            all[key] = value;
        }

        return all;
    }
}
