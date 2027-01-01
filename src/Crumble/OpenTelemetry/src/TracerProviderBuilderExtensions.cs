using OpenTelemetry.Trace;

namespace _42.Crumble.OpenTelemetry;

public static class TracerProviderBuilderExtensions
{
    // the source of the spans for calls of grains: ActivitySources.ApplicationGrainActivitySourceName of Orleans, which this
    // package does not reference, so that it can be used on each host
    private const string OrleansCallsSourceName = "Microsoft.Orleans.Application";

    /// <summary>
    /// Adds the spans of the crumbs and, when they run on Orleans, the ones of the calls between them. Orleans passes a
    /// trace on only while something listens to its calls, so without them each span of a crumb would start a trace of its
    /// own. The silos and the client also need <c>AddActivityPropagation()</c>.
    /// </summary>
    public static TracerProviderBuilder AddCrumbleTracing(this TracerProviderBuilder b)
        => b.AddSource(Telemetry.ACTIVITY_SOURCE_NAME, OrleansCallsSourceName);
}
