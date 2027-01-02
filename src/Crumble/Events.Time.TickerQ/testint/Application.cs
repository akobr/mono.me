using _42.Crumble.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TickerQ.DependencyInjection;
using TickerQ.Utilities.Enums;

namespace _42.Crumble.Events.Time.TickerQ.IntegrationTests;

/// <summary>An application on TickerQ with the crumbs of this project and their time events, started.</summary>
internal sealed class Application : IAsyncDisposable
{
    private readonly IHost _host;

    private Application(TestClock clock, TickerQStartMode startMode)
    {
        Clock = clock;
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = Environments.Development });
        builder.Logging.ClearProviders();

        builder.Services.AddSingleton<TimeProvider>(clock);
        builder.Services.AddSingleton<RunLog>();
        builder.Services.AddTickerQ();
        builder.Services.AddCrumble().AddCrumbs().AddTimeEvents();

        _host = builder.Build();
        _host.UseTickerQ(startMode);
    }

    public TestClock Clock { get; }

    public RunLog Runs => Get<RunLog>();

    /// <summary>Starts an application, and waits until its scheduler has looked at the clock.</summary>
    /// <param name="now">The time on the clock of the time events, in UTC.</param>
    /// <param name="startMode">When TickerQ starts.</param>
    public static async Task<Application> StartAsync(string now, TickerQStartMode startMode = TickerQStartMode.Immediate)
    {
        var application = new Application(new TestClock(now), startMode);
        await application._host.StartAsync();
        await application.Clock.WaitForPauseAsync();
        return application;
    }

    public T Get<T>()
        where T : notnull
    {
        return _host.Services.GetRequiredService<T>();
    }

    public Task StopAsync() => _host.StopAsync();

    public async ValueTask DisposeAsync()
    {
        Runs.Open(); // a test that failed can have left runs, and the stop waits for them
        await StopAsync();
        _host.Dispose();
    }
}
