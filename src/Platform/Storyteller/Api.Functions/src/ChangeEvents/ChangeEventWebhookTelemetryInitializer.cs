using Microsoft.ApplicationInsights.Channel;
using Microsoft.ApplicationInsights.DataContracts;
using Microsoft.ApplicationInsights.DependencyCollector;
using Microsoft.ApplicationInsights.Extensibility;

namespace _42.Platform.Storyteller.Api.ChangeEvents;

// The dependency telemetry of a webhook's delivery keeps only the scheme and the host of its URL: the path and the query
// of a webhook are often its credential (Slack, Teams, ?code=). The requests of ChangeEventWebhookClient carry its mark,
// which the dependency collector hands over with the request.
public sealed class ChangeEventWebhookTelemetryInitializer : ITelemetryInitializer
{
    public void Initialize(ITelemetry telemetry)
    {
        if (telemetry is not DependencyTelemetry dependency
            || !dependency.TryGetHttpRequestOperationDetail(out var request)
            || request?.RequestUri is not { } url
            || !request.Options.TryGetValue(ChangeEventWebhookClient.RequestMark, out var isWebhook)
            || !isWebhook)
        {
            return;
        }

        Reduce(dependency, request.Method.Method, url);
    }

    // The name, the data and the target of the telemetry as the method and the scheme and host of the URL.
    internal static void Reduce(DependencyTelemetry dependency, string method, Uri url)
    {
        var host = url.IsDefaultPort ? url.Host : $"{url.Host}:{url.Port}";
        dependency.Name = $"{method} {host}";
        dependency.Data = $"{url.Scheme}://{host}";
        dependency.Target = host;
    }
}
