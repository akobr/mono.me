namespace _42.Crumble.Runtime.Orleans.IntegrationTests;

/// <summary>A <see cref="ContextVolumeClient"/> of a typed volume.</summary>
public sealed class ContextVolumeClient<TVolumeContext>(ICrumbExecutionContext context)
    : ContextVolumeClient(context), IVolumeClient<TVolumeContext>
    where TVolumeContext : IVolumeContext;
