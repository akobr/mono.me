namespace _42.Crumble.Runtime.Orleans.IntegrationTests;

/// <summary>Crumbs that tell which volume and folder their clients have.</summary>
public class VolumeCrumbs(
    IVolumeClient volume,
    IVolumeClient<VolumeCrumbs.TenantFolder> tenantFolder,
    ICrumbExecutionContextProvider contextProvider,
    IVolumeCrumbsExecutor executor)
{
    /// <summary>The places of the two clients in this crumb, and in one that it calls after its chain has got a volume.</summary>
    [Crumb]
    public async Task<string[]> Enter(string volumeKey)
    {
        var own = await Places();
        contextProvider.GetExecutionContext().Properties[VolumeKeys.PropertyName] = volumeKey;
        return [.. own, .. await executor.Places()];
    }

    [Crumb]
    public async Task<string[]> Places() =>
        [await volume.GetItems(string.Empty).FirstAsync(), await tenantFolder.GetItems(string.Empty).FirstAsync()];

    public sealed class TenantFolder(ICrumbExecutionContextProvider contextProvider) : IVolumeContext
    {
        public string? VolumeKey => null;

        public string RootPath => $"tenants/{contextProvider.GetExecutionContext().ContextKey}";
    }
}
