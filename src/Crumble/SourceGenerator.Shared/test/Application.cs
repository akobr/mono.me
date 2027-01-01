using _42.Crumble.InProcess;
using Microsoft.Extensions.DependencyInjection;

namespace _42.Crumble.SourceGenerator.Shared.UnitTests;

/// <summary>An application with the crumbs of this project on the second host, set up as on each other one.</summary>
internal sealed class Application : IAsyncDisposable
{
    private readonly ServiceProvider _services = new ServiceCollection()
        .AddLogging()
        .AddSingleton<Checkpoint>()
        .AddSingleton<OrderLog>()
        .AddCrumble()
        .AddCrumbs()
        .BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });

    public IFlowClient Flow => Get<IFlowClient>();

    public InProcessEvents Events => Get<InProcessEvents>();

    public Checkpoint Checkpoint => Get<Checkpoint>();

    public T Get<T>()
        where T : notnull
    {
        return _services.GetRequiredService<T>();
    }

    public ValueTask DisposeAsync() => _services.DisposeAsync();
}
