namespace _42.Crumble.Runtime.Orleans.IntegrationTests;

/// <summary>A crumb that runs, but whose service cannot be disposed after it.</summary>
public class UndisposableCrumbs(UndisposableCrumbs.Service service)
{
    [Crumb]
    public string? Work() => service.ToString();

    public sealed class Service : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => throw new InvalidOperationException("This service cannot be disposed.");
    }
}
