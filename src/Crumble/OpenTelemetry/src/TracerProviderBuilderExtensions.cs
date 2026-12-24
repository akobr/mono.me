using OpenTelemetry.Trace;
using Orleans.Diagnostics;

namespace _42.Crumble.OpenTelemetry;

public static class TracerProviderBuilderExtensions
{
    /// <summary>
    /// Adds the spans of the crumbs and the ones of the Orleans calls between them. Orleans passes a trace on only while
    /// something listens to its calls, so without them each span of a crumb would start a trace of its own. The
    /// silos and the client also need <c>AddActivityPropagation()</c>.
    /// </summary>
    public static TracerProviderBuilder AddCrumbleTracing(this TracerProviderBuilder b)
        => b.AddSource(Telemetry.ACTIVITY_SOURCE_NAME, ActivitySources.ApplicationGrainActivitySourceName);
}
