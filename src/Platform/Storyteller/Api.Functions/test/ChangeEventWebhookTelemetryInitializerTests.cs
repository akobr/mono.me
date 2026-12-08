using _42.Platform.Storyteller.Api.ChangeEvents;

using Microsoft.ApplicationInsights.DataContracts;
using Microsoft.ApplicationInsights.DependencyCollector;

namespace _42.Platform.Storyteller.Api.Functions.UnitTests;

// The dependency telemetry of a webhook's request keeps the scheme and the host of its URL only; every other dependency is
// left as it is.
public class ChangeEventWebhookTelemetryInitializerTests
{
    private const string Url = "https://hooks.example.com/services/T000/B000/secret-token?code=abc";

    [Fact]
    public void AWebhooksRequest_IsReducedToItsHost()
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, Url);
        request.Options.Set(ChangeEventWebhookClient.RequestMark, true);
        var dependency = Dependency(request);

        new ChangeEventWebhookTelemetryInitializer().Initialize(dependency);

        dependency.Name.ShouldBe("POST hooks.example.com");
        dependency.Data.ShouldBe("https://hooks.example.com");
        dependency.Target.ShouldBe("hooks.example.com");
        dependency.ResultCode.ShouldBe("204");
    }

    [Fact]
    public void APortThatIsNotTheDefault_StaysWithTheHost()
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "http://localhost:7071/api/hooks/secret-token");
        request.Options.Set(ChangeEventWebhookClient.RequestMark, true);
        var dependency = Dependency(request);

        new ChangeEventWebhookTelemetryInitializer().Initialize(dependency);

        dependency.Name.ShouldBe("POST localhost:7071");
        dependency.Data.ShouldBe("http://localhost:7071");
        dependency.Target.ShouldBe("localhost:7071");
    }

    [Fact]
    public void AnyOtherRequest_IsLeftAsItIs()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://login.example.com/.well-known/openid-configuration");
        var dependency = Dependency(request);

        new ChangeEventWebhookTelemetryInitializer().Initialize(dependency);

        dependency.Name.ShouldBe("GET /.well-known/openid-configuration");
        dependency.Data.ShouldBe("https://login.example.com/.well-known/openid-configuration");

        var trace = new TraceTelemetry("not a dependency");
        new ChangeEventWebhookTelemetryInitializer().Initialize(trace);
        trace.Message.ShouldBe("not a dependency");
    }

    // A dependency as the collector of Application Insights tracks an HttpClient request: its request as an operation
    // detail, which telemetry initializers read.
    private static DependencyTelemetry Dependency(HttpRequestMessage request)
    {
        var url = request.RequestUri!;
        var dependency = new DependencyTelemetry("Http", url.IsDefaultPort ? url.Host : $"{url.Host}:{url.Port}", $"{request.Method} {url.AbsolutePath}", url.ToString())
        {
            ResultCode = "204",
        };
        dependency.SetOperationDetail("HttpRequest", request);
        dependency.TryGetHttpRequestOperationDetail(out var detail).ShouldBeTrue("the collector's name of the detail");
        detail.ShouldBeSameAs(request);
        return dependency;
    }
}
