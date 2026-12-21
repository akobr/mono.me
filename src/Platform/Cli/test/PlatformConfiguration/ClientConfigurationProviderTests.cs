using System;
using System.Collections.Generic;
using System.IO.Abstractions.TestingHelpers;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using _42.Platform.Cli.PlatformConfiguration;
using _42.Platform.Cli.UnitTests.Authentication;
using _42.Platform.Storyteller.Clients;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;
using Xunit;

namespace _42.Platform.Cli.UnitTests.PlatformConfiguration;

// What sform reads of its own settings from the platform: one wait for the first run against an API, then the cache, read
// again in the background once it is an hour old. Whatever goes wrong, sform has its own values and never fails.
public class ClientConfigurationProviderTests
{
    private const string BaseUrl = "https://api.example.test/api";
    private const string Url = $"{BaseUrl}/{ClientsContract.ConfigurationRoute}";
    private const string Dsn = "https://key@o1.ingest.de.sentry.io/2";

    private static readonly string CachePath = MockUnixSupport.Path(@"C:\user\.42for.net\client-configuration.cache.json");

    private readonly MockFileSystem _fileSystem = new();
    private readonly ScriptedHttpHandler _http = new();
    private readonly ManualTimeProvider _time = new(new DateTimeOffset(2026, 12, 21, 10, 0, 0, TimeSpan.Zero));
    private readonly Dictionary<string, string?> _environment = new(StringComparer.Ordinal);

    [Fact]
    public void TheFirstRun_AsksTheApi_WithTheClientKeyOnly()
    {
        Answer("phc_platform");

        var settings = Create().Get();

        settings.PostHogProjectToken.ShouldBe("phc_platform");
        settings.SentryDsn.ShouldBeNull();
        var request = _http.Requests.ShouldHaveSingleItem();
        request.Uri.ShouldBe(new Uri(Url));
        request.Method.ShouldBe(HttpMethod.Get);
        request.Authorization.ShouldBeNull();
        request.Headers!.ShouldContainKeyAndValue(ClientsContract.KeyHeader, ClientsContract.Key);
        request.Headers!.ShouldNotContainKey("If-None-Match");
    }

    [Fact]
    public void OneRun_AsksOnce()
    {
        Answer("phc_platform");
        var provider = Create();

        provider.Get().ShouldBeSameAs(provider.Get());

        _http.Requests.Count.ShouldBe(1);
    }

    [Fact]
    public void WithinAnHour_TheNextRunTakesTheCache_WithoutARequest()
    {
        Answer("phc_platform");
        Create().Get();
        _time.Now += ClientConfigurationProvider.FreshFor - TimeSpan.FromSeconds(1);

        var provider = Create();

        provider.Get().PostHogProjectToken.ShouldBe("phc_platform");
        provider.BackgroundRead.IsCompleted.ShouldBeTrue();
        _http.Requests.Count.ShouldBe(1);
    }

    // No run after the first one waits: the old values serve this run, and the new ones the next.
    [Fact]
    public async Task AfterAnHour_TheRunTakesTheOldValues_AndTheNextRunTheNewOnes()
    {
        Answer("phc_old", "\"a\"");
        Create().Get();
        _time.Now += ClientConfigurationProvider.FreshFor;
        Answer("phc_new", "\"b\"");

        var provider = Create();
        provider.Get().PostHogProjectToken.ShouldBe("phc_old");
        await provider.BackgroundRead;

        _http.Requests[1].Headers!.ShouldContainKeyAndValue("If-None-Match", "\"a\"");
        Create().Get().PostHogProjectToken.ShouldBe("phc_new");
        _http.Requests.Count.ShouldBe(2);
    }

    [Fact]
    public async Task ANotModifiedAnswer_KeepsTheValues_ForAnotherHour()
    {
        Answer("phc_platform", "\"a\"");
        Create().Get();
        _time.Now += ClientConfigurationProvider.FreshFor;
        _http.Respond(HttpStatusCode.NotModified, string.Empty, ("ETag", "\"a\""));
        var provider = Create();
        provider.Get();
        await provider.BackgroundRead;
        _time.Now += ClientConfigurationProvider.FreshFor - TimeSpan.FromSeconds(1);

        Create().Get().PostHogProjectToken.ShouldBe("phc_platform");

        _http.Requests.Count.ShouldBe(2);
    }

    // The first run offline: no value, and no other run waits for the same API again.
    [Fact]
    public async Task AFailedFirstRead_IsRemembered_AndTriedAgainInTheBackground()
    {
        _http.Fail(new HttpRequestException("No such host is known."));
        Create().Get().ShouldBe(new ClientConfiguration());

        _time.Now += ClientConfigurationProvider.RetryAfterFailure - TimeSpan.FromSeconds(1);
        Create().Get().ShouldBe(new ClientConfiguration());
        _http.Requests.Count.ShouldBe(1);

        _time.Now += TimeSpan.FromSeconds(1);
        Answer("phc_platform");
        var provider = Create();
        provider.Get().ShouldBe(new ClientConfiguration());
        await provider.BackgroundRead;
        Create().Get().PostHogProjectToken.ShouldBe("phc_platform");
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError, "")]
    [InlineData(HttpStatusCode.TooManyRequests, "")]
    [InlineData(HttpStatusCode.OK, "<html>")]
    [InlineData(HttpStatusCode.OK, """{"Sform":{"SentryDsn":{}}}""")]
    public async Task AFailureLater_KeepsWhatWasReadBefore(HttpStatusCode status, string body)
    {
        Answer("phc_platform", "\"a\"");
        Create().Get();
        _time.Now += ClientConfigurationProvider.FreshFor;
        _http.Respond(status, body);
        var provider = Create();
        provider.Get();
        await provider.BackgroundRead;

        Create().Get().PostHogProjectToken.ShouldBe("phc_platform");

        _http.Requests.Count.ShouldBe(2);
    }

    // An older API without the endpoint, or a newer one with another key, says nothing: also what it said before is gone.
    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.NotFound)]
    public async Task ARefusal_IsAnAnswerWithoutValues(HttpStatusCode status)
    {
        Answer("phc_platform", "\"a\"");
        Create().Get();
        _time.Now += ClientConfigurationProvider.FreshFor;
        _http.Respond(status, "{}");
        var provider = Create();
        provider.Get();
        await provider.BackgroundRead;
        _time.Now += ClientConfigurationProvider.RetryAfterFailure;

        Create().Get().ShouldBe(new ClientConfiguration());

        _http.Requests.Count.ShouldBe(2);
    }

    [Fact]
    public void AnotherApi_HasItsOwnEntry()
    {
        Answer("phc_one");
        Answer("phc_two");
        Create().Get();

        Create("https://other.example.test/api").Get().PostHogProjectToken.ShouldBe("phc_two");
        Create($"{BaseUrl}/").Get().PostHogProjectToken.ShouldBe("phc_one");

        _http.Requests.Count.ShouldBe(2);
    }

    [Fact]
    public void ABrokenCache_IsReadAsNone()
    {
        _fileSystem.AddFile(CachePath, new MockFileData("{ \"entries\": [ null, { "));
        Answer("phc_platform");

        Create().Get().PostHogProjectToken.ShouldBe("phc_platform");
        Create().Get().PostHogProjectToken.ShouldBe("phc_platform");

        _http.Requests.Count.ShouldBe(1);
    }

    [Theory]
    [InlineData("""{ "entries": [ null ] }""")]
    [InlineData("""{ "entries": null }""")]
    [InlineData("""{ "entries": [ { "baseUrl": "https://api.example.test/api", "settings": null } ] }""")]
    [InlineData("null")]
    public void AnEditedCache_NeverFailsTheRun(string content)
    {
        _fileSystem.AddFile(CachePath, new MockFileData(content));
        Answer("phc_platform");

        Create().Get().PostHogProjectToken.ShouldBe("phc_platform");
    }

    // Nothing is sent when telemetry is off, not even the question where to send it.
    [Theory]
    [InlineData("DO_NOT_TRACK")]
    [InlineData("SFORM_TELEMETRY_OPTOUT")]
    public void WithTelemetryTurnedOff_NothingIsAsked(string variable)
    {
        _environment[variable] = "1";

        Create().Get().ShouldBe(new ClientConfiguration());

        _http.Requests.ShouldBeEmpty();
        _fileSystem.File.Exists(CachePath).ShouldBeFalse();
    }

    // Over plain http anybody in between could answer; the local API is the exception, as for credentials.
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not an address")]
    [InlineData("http://api.example.test/api")]
    [InlineData("https://user:password@api.example.test/api")]
    [InlineData("https://api.example.test/api?tenant=1")]
    public void AnAddressThatIsNotSafe_IsNotAsked(string? baseUrl)
    {
        Create(baseUrl).Get().ShouldBe(new ClientConfiguration());

        _http.Requests.ShouldBeEmpty();
    }

    [Fact]
    public void TheLocalApi_IsAsked()
    {
        Answer("phc_local");

        Create("http://localhost:7071/api").Get().PostHogProjectToken.ShouldBe("phc_local");

        _http.Requests.ShouldHaveSingleItem().Uri.ShouldBe(new Uri("http://localhost:7071/api/internal/v1/clients/configuration"));
    }

    // A server that accepts the connection and never answers.
    [Fact]
    public void ASlowApi_IsNotWaitedForLongerThanTheTimeout()
    {
        var provider = new ClientConfigurationProvider(new StubHttpClientFactory(new SilentHandler()), _fileSystem, () => CachePath, BaseUrl, _environment.GetValueOrDefault, _time, NullLogger.Instance);
        var watch = System.Diagnostics.Stopwatch.StartNew();

        provider.Get().ShouldBe(new ClientConfiguration());

        watch.Elapsed.ShouldBeLessThan(ClientConfigurationProvider.ReadTimeout + TimeSpan.FromSeconds(5));
    }

    // Settings of a newer API that this sform doesn't know are ignored; an empty value is kept: it turns the feature off.
    [Fact]
    public void UnknownMembers_AreIgnored_AndAnEmptyValueIsKept()
    {
        _http.Respond(HttpStatusCode.OK, """{"Sform":{"SentryDsn":"","Color":"red"},"AdminUi":{"SentryDsn":"x"},"Mcp":{}}""");

        Create().Get().ShouldBe(new ClientConfiguration { SentryDsn = string.Empty });
        Create().Get().ShouldBe(new ClientConfiguration { SentryDsn = string.Empty });
    }

    private ClientConfigurationProvider Create(string? baseUrl = BaseUrl)
    {
        return new ClientConfigurationProvider(new StubHttpClientFactory(_http), _fileSystem, () => CachePath, baseUrl, _environment.GetValueOrDefault, _time, NullLogger.Instance);
    }

    private void Answer(string token, string entityTag = "\"1\"")
    {
        _http.Respond(HttpStatusCode.OK, $$$"""{"Sform":{"PostHogProjectToken":"{{{token}}}"},"AdminUi":{"SentryDsn":"{{{Dsn}}}"}}""", ("ETag", entityTag));
    }

    private sealed class SilentHandler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            throw new InvalidOperationException("Not reached.");
        }
    }
}
