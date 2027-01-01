namespace _42.Crumble.Events.Message.AzureStorageQueue.UnitTests;

internal sealed class HostState : ICrumbHostState
{
    private volatile bool _takesCalls = true;

    public bool TakesCalls
    {
        get => _takesCalls;
        set => _takesCalls = value;
    }
}
