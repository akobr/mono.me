namespace _42.Crumble.Runtime.Orleans.IntegrationTests;

/// <summary>A volume client that stores nothing and keeps the execution context it was created with.</summary>
public class ContextVolumeClient(ICrumbExecutionContext context) : NullVolumeClient
{
    public ICrumbExecutionContext Context { get; } = context;
}
