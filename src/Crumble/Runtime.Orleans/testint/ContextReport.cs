using Orleans;
using Orleans.Runtime;

namespace _42.Crumble.Runtime.Orleans.IntegrationTests;

/// <summary>What a crumb of <see cref="ContextCrumbs"/> saw of its execution context.</summary>
/// <param name="ContextKey">The key of the context the runtime prepared, which comes from the grain key.</param>
/// <param name="ProviderKey">The key the context provider gives, which generated executors use for their calls.</param>
/// <param name="ExecutionId">The id of the context.</param>
/// <param name="Flags">The flags, sorted.</param>
/// <param name="Properties">The properties as <c>name=value</c>, sorted.</param>
/// <param name="IsPipelineContext">The provider gives the same context object the runtime passes to the middleware.</param>
/// <param name="IsVolumeContext">The injected volume client was created with that same context object.</param>
/// <param name="Silo">The silo the crumb ran on.</param>
[GenerateSerializer]
public sealed record ContextReport(
    [property: Id(0)] string ContextKey,
    [property: Id(1)] string? ProviderKey,
    [property: Id(2)] Guid ExecutionId,
    [property: Id(3)] string[] Flags,
    [property: Id(4)] string[] Properties,
    [property: Id(5)] bool IsPipelineContext,
    [property: Id(6)] bool IsVolumeContext,
    [property: Id(7)] string Silo)
{
    public static ContextReport Of(ICrumbExecutionContextProvider provider, IVolumeClient volume, ILocalSiloDetails silo)
    {
        var context = provider.GetExecutionContext();

        return new ContextReport(
            context.ContextKey,
            provider.ContextKey,
            context.Id,
            [.. context.Flags.Order(StringComparer.Ordinal)],
            [.. context.Properties.Select(static pair => $"{pair.Key}={pair.Value}").Order(StringComparer.Ordinal)],
            ReferenceEquals(context, RecordingMiddlewaresProvider.PipelineContext),
            volume is ContextVolumeClient client && ReferenceEquals(context, client.Context),
            silo.SiloAddress.ToString());
    }
}
