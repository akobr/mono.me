using System.Reflection;
using System.Text.Json;

using _42.Platform.Storyteller.Api.Clients;
using _42.Platform.Storyteller.Api.Models;
using _42.Platform.Storyteller.Api.V1;
using _42.Platform.Storyteller.Clients;
using _42.Platform.Storyteller.Sdk.Configuring;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace _42.Platform.Storyteller.Api.Functions.UnitTests.Clients;

// GET internal/v1/clients/configuration: the public settings of sform and the admin UI, for a caller with the client key.
public sealed class InternalClientsHttpTests : IDisposable
{
    // The item key of the ASP.NET Core integration, where FunctionContext.GetHttpContext() looks.
    private const string HttpContextItem = "HttpRequestContext";
    private const string Dsn = "https://0123456789abcdef@o1.ingest.de.sentry.io/2";
    private const string Token = "phc_test";
    private const string Host = "https://eu.i.posthog.com";

    private readonly ClientsRateLimiter _rateLimiter = new();
    private readonly CapturingLogger<InternalClientsHttp> _logger = new();

    // Without the own configuration: no source, so the app settings are the answer.
    private readonly TestRefreshers _refreshers = new();

    [Fact]
    public void WithTheClientKey_AnswersTheSettingsOfBothClients()
    {
        var options = new ClientsOptions
        {
            Sform = new ClientOptions { SentryDsn = Dsn, PostHogProjectToken = Token, PostHogHost = Host },
            AdminUi = new AdminUiClientOptions { SentryDsn = string.Empty },
        };
        var request = Request();

        Body(Get(options, request)).ShouldBe(
            $$$"""{"Sform":{"SentryDsn":"{{{Dsn}}}","PostHogProjectToken":"{{{Token}}}","PostHogHost":"{{{Host}}}"},"AdminUi":{"SentryDsn":""}}""");
        ResponseHeader(request, "Cache-Control").ShouldBe("private, max-age=300");
    }

    // A boolean in the answer, whatever its case in the configuration; a blank one says nothing (424-607).
    [Theory]
    [InlineData("false", """{"AdminUi":{"ShowNotOffered":false}}""")]
    [InlineData("True", """{"AdminUi":{"ShowNotOffered":true}}""")]
    [InlineData("", "{}")]
    [InlineData(null, "{}")]
    public void TheSwitchOfTheAdminUi_IsAnsweredAsABoolean(string? value, string body)
    {
        Body(Get(new ClientsOptions { AdminUi = new AdminUiClientOptions { ShowNotOffered = value } }, Request())).ShouldBe(body);
    }

    // A deployment without the section needs no step before its clients work: they use their own values.
    [Fact]
    public void WithoutAnySetting_AnswersAnEmptyObject()
    {
        Body(Get(new ClientsOptions(), Request())).ShouldBe("{}");
        Body(Get(new ClientsOptions { Sform = new ClientOptions() }, Request())).ShouldBe("{}");
    }

    // The API publishes field by field: whatever else a writer puts into the section stays on the server.
    [Fact]
    public void OtherMembersOfTheSection_AreNotPublished()
    {
        using var services = new ServiceCollection()
            .AddClientsConfiguration(new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Clients:Sform:PostHogHost"] = Host,
                    ["Clients:Sform:ApiKey"] = "k3y-s3cret",
                    ["Clients:Sform:ShowNotOffered"] = "false",
                    ["Clients:Mcp:Password"] = "k3y-s3cret",
                    ["Exhibition:Owner"] = "k3y-s3cret",
                })
                .Build())
            .BuildServiceProvider();
        var http = new InternalClientsHttp(services.GetRequiredService<IOptionsMonitor<ClientsOptions>>(), _refreshers, services.GetRequiredService<ClientsRateLimiter>(), _logger);

        Body(http.GetClientsConfiguration(Request())).ShouldBe($$$"""{"Sform":{"PostHogHost":"{{{Host}}}"}}""");
    }

    [Fact]
    public void TheContract_HasOnlyTheKnownSettings()
    {
        Names<ClientsConfiguration>().ShouldBe(["Sform", "AdminUi"]);
        Names<ClientConfiguration>().ShouldBe(["SentryDsn", "PostHogProjectToken", "PostHogHost"], "a new setting is readable by anybody: add its validation rule to ClientsOptionsValidator first");
        Names<AdminUiClientConfiguration>().ShouldBe(["ShowNotOffered", .. Names<ClientConfiguration>()], ignoreOrder: true);

        static IEnumerable<string> Names<T>() => typeof(T).GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(property => property.Name);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("2s-client-00000000000000000000000000000000")]
    [InlineData(ClientsContract.Key + " ")]
    [InlineData(ClientsContract.Key + "," + ClientsContract.Key)]
    public void WithoutTheClientKey_Answers401_WithoutASetting(string? key)
    {
        var request = Request(key);

        var result = Get(new ClientsOptions { Sform = new ClientOptions { SentryDsn = Dsn } }, request).ShouldBeOfType<ObjectResult>();

        result.StatusCode.ShouldBe(StatusCodes.Status401Unauthorized);
        result.Value.ShouldBeOfType<ErrorResponse>().ErrorCode.ShouldBe(ErrorCodes.ClientKeyInvalid);
        ResponseHeader(request, "Cache-Control").ShouldBe("no-store");
        ResponseHeader(request, "ETag").ShouldBeEmpty();
    }

    [Fact]
    public void TheEntityTag_FollowsTheValues_AndAnswers304ForTheSame()
    {
        var options = new ClientsOptions { Sform = new ClientOptions { PostHogProjectToken = Token } };
        var first = Request();
        Get(options, first);
        var entityTag = ResponseHeader(first, "ETag");

        var second = Request(headers: ("If-None-Match", entityTag));
        Get(options, second).ShouldBeOfType<StatusCodeResult>().StatusCode.ShouldBe(StatusCodes.Status304NotModified);
        ResponseHeader(second, "ETag").ShouldBe(entityTag);

        var changed = Request(headers: ("If-None-Match", entityTag));
        Get(new ClientsOptions { Sform = new ClientOptions { PostHogProjectToken = "phc_other" } }, changed).ShouldBeOfType<OkObjectResult>();
        ResponseHeader(changed, "ETag").ShouldNotBe(entityTag);

        // Unset and turned off differ for a client, so they differ here.
        var unset = Request();
        var off = Request();
        Get(new ClientsOptions(), unset);
        Get(new ClientsOptions { Sform = new ClientOptions { SentryDsn = string.Empty } }, off);
        ResponseHeader(off, "ETag").ShouldNotBe(ResponseHeader(unset, "ETag"));

        var hidden = Request();
        var shown = Request();
        Get(new ClientsOptions { AdminUi = new AdminUiClientOptions { ShowNotOffered = "false" } }, hidden);
        Get(new ClientsOptions { AdminUi = new AdminUiClientOptions { ShowNotOffered = "true" } }, shown);
        ResponseHeader(hidden, "ETag").ShouldNotBe(ResponseHeader(shown, "ETag"));
    }

    // A change of the own configuration applies to the next request, without a restart.
    [Fact]
    public void AChangedValue_IsInTheNextAnswer()
    {
        var monitor = new TestOptionsMonitor<ClientsOptions>(new ClientsOptions());
        var http = new InternalClientsHttp(monitor, _refreshers, _rateLimiter, _logger);
        Body(http.GetClientsConfiguration(Request())).ShouldBe("{}");

        monitor.Value = new ClientsOptions { AdminUi = new AdminUiClientOptions { PostHogHost = Host } };

        Body(http.GetClientsConfiguration(Request())).ShouldBe($$$"""{"AdminUi":{"PostHogHost":"{{{Host}}}"}}""");
    }

    // While the provider rolls a refused document back. Not an answer without values: the clients would keep it, and a
    // setting that the platform turned off would be on again. The answer and the log name no value.
    [Fact]
    public void WhileTheSettingsAreNotValid_Answers503_AndWarns()
    {
        var monitor = new TestOptionsMonitor<ClientsOptions>(new ClientsOptions())
        {
            Failure = new OptionsValidationException(string.Empty, typeof(ClientsOptions), ["Clients:Sform:SentryDsn must be …"]),
        };

        var request = Request();

        var result = new InternalClientsHttp(monitor, _refreshers, _rateLimiter, _logger).GetClientsConfiguration(request).ShouldBeOfType<ObjectResult>();

        result.StatusCode.ShouldBe(StatusCodes.Status503ServiceUnavailable);
        result.Value.ShouldBeOfType<ErrorResponse>().ErrorCode.ShouldBe(ErrorCodes.ClientsConfigurationUnavailable);
        ResponseHeader(request, "Cache-Control").ShouldBe("no-store");
        _logger.Entries.ShouldHaveSingleItem().Level.ShouldBe(LogLevel.Warning);
    }

    // A new instance has not read its own configuration yet: an empty object would be kept by the clients as the
    // platform's answer, so it answers 503 with Retry-After, never stored.
    [Fact]
    public void BeforeTheFirstReadOfTheOwnConfiguration_Answers503WithRetryAfter()
    {
        _refreshers.Add(StorytellerConfigurationOrigin.Empty);
        var request = Request();

        var result = Get(new ClientsOptions { Sform = new ClientOptions { SentryDsn = Dsn } }, request).ShouldBeOfType<ObjectResult>();

        result.StatusCode.ShouldBe(StatusCodes.Status503ServiceUnavailable);
        result.Value.ShouldBeOfType<ErrorResponse>().ErrorCode.ShouldBe(ErrorCodes.ClientsConfigurationUnavailable);
        ResponseHeader(request, "Retry-After").ShouldBe("5");
        ResponseHeader(request, "Cache-Control").ShouldBe("no-store");
    }

    // Once a document is applied, the answer is the settings again; a failed later read keeps the applied document.
    [Fact]
    public void AfterTheFirstReadOfTheOwnConfiguration_AnswersTheSettings()
    {
        _refreshers.Add(StorytellerConfigurationOrigin.Platform);

        var result = Get(new ClientsOptions { Sform = new ClientOptions { SentryDsn = Dsn } }, Request());

        Body(result).ShouldContain(Dsn);
    }

    // The key is checked first: a caller without it learns nothing about the state of the instance.
    [Fact]
    public void BeforeTheFirstRead_WithoutTheClientKey_Answers401()
    {
        _refreshers.Add(StorytellerConfigurationOrigin.Empty);

        var result = Get(new ClientsOptions(), Request(key: null)).ShouldBeOfType<ObjectResult>();

        result.StatusCode.ShouldBe(StatusCodes.Status401Unauthorized);
    }

    // Requests with a wrong key count too.
    [Fact]
    public void OverTheRateLimit_Answers429WithRetryAfter()
    {
        for (var index = 0; index < ClientsRateLimiter.PermitsPerWindow; index++)
        {
            Get(new ClientsOptions(), Request(key: "guess")).ShouldBeOfType<ObjectResult>().StatusCode.ShouldBe(StatusCodes.Status401Unauthorized);
        }

        var request = Request();
        var result = Get(new ClientsOptions(), request).ShouldBeOfType<ObjectResult>();

        result.StatusCode.ShouldBe(StatusCodes.Status429TooManyRequests);
        result.Value.ShouldBeOfType<ErrorResponse>().ErrorCode.ShouldBe(ErrorCodes.RateLimited);
        int.Parse(ResponseHeader(request, "Retry-After")).ShouldBeInRange(1, 60);
        ResponseHeader(request, "Cache-Control").ShouldBe("no-store");
    }

    // Internal: anonymous for the host, and with no OpenAPI attribute, which is what puts a route into the document.
    [Fact]
    public void TheFunction_IsAnonymous_AndHasNoOpenApiAttribute()
    {
        var method = typeof(InternalClientsHttp).GetMethod(nameof(InternalClientsHttp.GetClientsConfiguration))!;
        var trigger = method.GetParameters()
            .Select(parameter => parameter.GetCustomAttribute<HttpTriggerAttribute>())
            .OfType<HttpTriggerAttribute>()
            .ShouldHaveSingleItem();

        method.GetCustomAttribute<FunctionAttribute>()!.Name.ShouldBe(nameof(InternalClientsHttp.GetClientsConfiguration));
        trigger.AuthLevel.ShouldBe(AuthorizationLevel.Anonymous);
        trigger.Methods.ShouldNotBeNull().ShouldBe([Definitions.Methods.Get]);
        trigger.Route.ShouldBe("internal/v1/clients/configuration");
        method.GetCustomAttributes().Concat(typeof(InternalClientsHttp).GetCustomAttributes())
            .Select(attribute => attribute.GetType().Name)
            .ShouldNotContain(name => name.StartsWith("OpenApi", StringComparison.Ordinal));
    }

    public void Dispose()
    {
        _rateLimiter.Dispose();
    }

    private static TestHttpRequestData Request(string? key = ClientsContract.Key, params (string Name, string Value)[] headers)
    {
        var all = headers.ToDictionary(header => header.Name, header => header.Value);

        if (key is not null)
        {
            all[ClientsContract.KeyHeader] = key;
        }

        var (_, request) = FunctionTestDoubles.CreateRequest(new ServiceCollection().BuildServiceProvider(), all);
        request.FunctionContext.Items[HttpContextItem] = new DefaultHttpContext();
        return request;
    }

    private static string ResponseHeader(TestHttpRequestData request, string name)
    {
        return ((HttpContext)request.FunctionContext.Items[HttpContextItem]).Response.Headers[name].ToString();
    }

    private static string Body(IActionResult result)
    {
        return JsonSerializer.Serialize(result.ShouldBeOfType<OkObjectResult>().Value, FunctionTestDoubles.ApiJsonSerializerOptions);
    }

    private IActionResult Get(ClientsOptions options, TestHttpRequestData request)
    {
        return new InternalClientsHttp(new TestOptionsMonitor<ClientsOptions>(options), _refreshers, _rateLimiter, _logger).GetClientsConfiguration(request);
    }

    private sealed class TestRefreshers : IStorytellerConfigurationRefresherProvider
    {
        private readonly List<IStorytellerConfigurationRefresher> _refreshers = [];

        public IReadOnlyList<IStorytellerConfigurationRefresher> Refreshers => _refreshers;

        public void Add(StorytellerConfigurationOrigin origin)
        {
            _refreshers.Add(new TestRefresher(new StorytellerConfigurationStatus { ActiveKey = "@42dotnet.main.default.exe.42.storyteller.system", Origin = origin }));
        }
    }

    private sealed class TestRefresher(StorytellerConfigurationStatus status) : IStorytellerConfigurationRefresher
    {
        public string ActiveKey => Status.ActiveKey;

        public StorytellerConfigurationStatus Status { get; } = status;

        public Task<bool> TryRefreshAsync(CancellationToken cancellationToken = default) => Task.FromResult(true);

        public Task SwitchKeyAsync(string key, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
