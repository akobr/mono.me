using System.Reflection;
using System.Text.Json;

using _42.Platform.Storyteller.Api.Clients;
using _42.Platform.Storyteller.Api.Models;
using _42.Platform.Storyteller.Api.V1;
using _42.Platform.Storyteller.Clients;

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

    [Fact]
    public void WithTheClientKey_AnswersTheSettingsOfBothClients()
    {
        var options = new ClientsOptions
        {
            Sform = new ClientOptions { SentryDsn = Dsn, PostHogProjectToken = Token, PostHogHost = Host },
            AdminUi = new ClientOptions { SentryDsn = string.Empty },
        };
        var request = Request();

        Body(Get(options, request)).ShouldBe(
            $$$"""{"Sform":{"SentryDsn":"{{{Dsn}}}","PostHogProjectToken":"{{{Token}}}","PostHogHost":"{{{Host}}}"},"AdminUi":{"SentryDsn":""}}""");
        ResponseHeader(request, "Cache-Control").ShouldBe("private, max-age=300");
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
                    ["Clients:Mcp:Password"] = "k3y-s3cret",
                    ["Exhibition:Owner"] = "k3y-s3cret",
                })
                .Build())
            .BuildServiceProvider();
        var http = new InternalClientsHttp(services.GetRequiredService<IOptionsMonitor<ClientsOptions>>(), services.GetRequiredService<ClientsRateLimiter>(), _logger);

        Body(http.GetClientsConfiguration(Request())).ShouldBe($$$"""{"Sform":{"PostHogHost":"{{{Host}}}"}}""");
    }

    [Fact]
    public void TheContract_HasOnlyTheKnownSettings()
    {
        Names<ClientsConfiguration>().ShouldBe(["Sform", "AdminUi"]);
        Names<ClientConfiguration>().ShouldBe(["SentryDsn", "PostHogProjectToken", "PostHogHost"], "a new setting is readable by anybody: add its validation rule to ClientsOptionsValidator first");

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
    }

    // A change of the own configuration applies to the next request, without a restart.
    [Fact]
    public void AChangedValue_IsInTheNextAnswer()
    {
        var monitor = new TestOptionsMonitor<ClientsOptions>(new ClientsOptions());
        var http = new InternalClientsHttp(monitor, _rateLimiter, _logger);
        Body(http.GetClientsConfiguration(Request())).ShouldBe("{}");

        monitor.Value = new ClientsOptions { AdminUi = new ClientOptions { PostHogHost = Host } };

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

        var result = new InternalClientsHttp(monitor, _rateLimiter, _logger).GetClientsConfiguration(request).ShouldBeOfType<ObjectResult>();

        result.StatusCode.ShouldBe(StatusCodes.Status503ServiceUnavailable);
        result.Value.ShouldBeOfType<ErrorResponse>().ErrorCode.ShouldBe(ErrorCodes.ClientsConfigurationUnavailable);
        ResponseHeader(request, "Cache-Control").ShouldBe("no-store");
        _logger.Entries.ShouldHaveSingleItem().Level.ShouldBe(LogLevel.Warning);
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
        return new InternalClientsHttp(new TestOptionsMonitor<ClientsOptions>(options), _rateLimiter, _logger).GetClientsConfiguration(request);
    }
}
