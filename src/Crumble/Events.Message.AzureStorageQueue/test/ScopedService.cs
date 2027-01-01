namespace _42.Crumble.Events.Message.AzureStorageQueue.UnitTests;

internal sealed class ScopedService : IDisposable
{
    public bool IsDisposed { get; private set; }

    public void Dispose() => IsDisposed = true;
}
