namespace _42.Crumble.Runtime.Orleans.IntegrationTests;

/// <summary>A volume client that stores nothing and keeps what it was created with. It lists its volume and folder.</summary>
public class ContextVolumeClient(ICrumbExecutionContext context, IVolumeContext? volumeContext) : NullVolumeClient, IVolumeClient
{
    public ICrumbExecutionContext Context { get; } = context;

    IAsyncEnumerable<string> IVolumeClient.GetItems(string path, CancellationToken cancellationToken)
    {
        return new[] { $"{Context.GetVolumeKey(volumeContext)}:{volumeContext?.RootPath}" }.ToAsyncEnumerable();
    }
}
