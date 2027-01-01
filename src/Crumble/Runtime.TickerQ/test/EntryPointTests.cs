using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Shouldly;
using TickerQ.DependencyInjection;
using TickerQ.Utilities;
using TickerQ.Utilities.Entities;
using TickerQ.Utilities.Enums;
using TickerQ.Utilities.Interfaces;
using Xunit;

namespace _42.Crumble.Runtime.TickerQ.UnitTests;

/// <summary>What cannot work is refused at the registration, at the start or at the call, and not ignored.</summary>
public class EntryPointTests
{
    [Fact]
    public void Crumble_needs_TickerQ_before_it()
    {
        Should.Throw<InvalidOperationException>(() => new ServiceCollection().AddCrumble()).Message.ShouldContain("AddTickerQ()");
    }

    [Fact]
    public void Crumble_needs_the_default_entities()
    {
        var services = new ServiceCollection().AddTickerQ<OwnJob, CronTickerEntity>();

        Should.Throw<InvalidOperationException>(services.AddCrumble).Message.ShouldContain("entities");
    }

    [Fact]
    public async Task The_host_does_not_start_when_TickerQ_runs_no_jobs()
    {
        using var host = CreateHost(static _ => { }, static options => options.DisableBackgroundServices());

        (await Should.ThrowAsync<InvalidOperationException>(() => host.StartAsync())).Message.ShouldContain("DisableBackgroundServices()");
    }

    [Fact]
    public async Task The_host_does_not_start_when_a_function_of_TickerQ_has_the_key_of_a_crumb()
    {
        TickerFunctionProvider.RegisterFunctions(new Dictionary<string, (string, TickerTaskPriority, TickerFunctionDelegate, int)>
        {
            ["taken"] = (string.Empty, TickerTaskPriority.Normal, static (_, _, _) => Task.CompletedTask, 0),
        });
        using var host = CreateHost(static crumbs => crumbs.RegisterCrumb("taken", CreateCrumb()));

        (await Should.ThrowAsync<InvalidOperationException>(() => host.StartAsync())).Message.ShouldContain("'taken'");
    }

    [Fact]
    public void Two_crumbs_cannot_have_one_key()
    {
        var options = new TickerQCrumbOptions();
        var crumb = CreateCrumb();
        options.RegisterCrumb("a", crumb);

        options.RegisterCrumb("a", crumb); // by a second AddCrumbs()

        Should.Throw<InvalidOperationException>(() => options.RegisterCrumb("a", CreateCrumb())).Message.ShouldContain("'a'");
    }

    [Fact]
    public async Task A_call_needs_an_application_that_runs()
    {
        using var host = CreateHost(static crumbs => crumbs.RegisterCrumb("a", CreateCrumb()));
        var flow = host.Services.GetRequiredService<IFlowClient>();

        (await Should.ThrowAsync<InvalidOperationException>(() => flow.ExecuteCrumbAsync("a"))).Message.ShouldContain("cannot run now");

        await host.StartAsync();
        await flow.ExecuteCrumbAsync("a");
        await host.StopAsync();

        (await Should.ThrowAsync<InvalidOperationException>(() => flow.ExecuteCrumbAsync("a"))).Message.ShouldContain("cannot run now");
        (await Should.ThrowAsync<InvalidOperationException>(() => flow.StartCrumbAsync("a"))).Message.ShouldContain("cannot run now");
    }

    [Fact]
    public async Task Crumbs_wait_for_a_TickerQ_that_is_started_later()
    {
        using var host = CreateHost(static crumbs => crumbs.RegisterCrumb("a", CreateCrumb()), startMode: TickerQStartMode.Manual);
        await host.StartAsync();
        var flow = host.Services.GetRequiredService<IFlowClient>();

        host.Services.GetRequiredService<ICrumbHostState>().TakesCalls.ShouldBeFalse();
        await Should.ThrowAsync<InvalidOperationException>(() => flow.ExecuteCrumbAsync("a"));

        await host.Services.GetRequiredService<ITickerQHostScheduler>().StartAsync();
        await flow.ExecuteCrumbAsync("a");
        await host.StopAsync();
    }

    [Fact]
    public async Task A_wrong_call_fails_as_on_each_host()
    {
        using var host = CreateHost(static crumbs => crumbs.RegisterCrumb("a", CreateCrumb()));
        await host.StartAsync();
        var flow = host.Services.GetRequiredService<IFlowClient>();

        await Should.ThrowAsync<ArgumentNullException>(() => flow.ExecuteCrumbAsync(null!));
        (await Should.ThrowAsync<KeyNotFoundException>(() => flow.ExecuteCrumbAsync("b"))).Message.ShouldContain("'b'");
        await Should.ThrowAsync<InvalidCastException>(() => flow.ExecuteCrumbAsync("a", 5));
        await Should.ThrowAsync<InvalidCastException>(() => flow.ExecuteCrumbAsync<int>("a"));
        await Should.ThrowAsync<KeyNotFoundException>(() => flow.StartCrumbAsync("b"));
        await Should.ThrowAsync<InvalidCastException>(() => flow.StartCrumbAsync("a", 5));

        await host.StopAsync();
    }

    [Fact]
    public async Task The_stop_waits_for_the_crumbs_only_as_long_as_it_may()
    {
        var arrived = new TaskCompletionSource();
        var end = new TaskCompletionSource();
        using var host = CreateHost(crumbs => crumbs.RegisterCrumb("slow", TickerQCrumb.Create(
            (_, _) =>
            {
                arrived.SetResult();
                return end.Task;
            },
            isSingleAndSynchronized: false)));
        await host.StartAsync();
        var call = host.Services.GetRequiredService<IFlowClient>().ExecuteCrumbAsync("slow");
        await arrived.Task;

        using var limit = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));
        await host.StopAsync(limit.Token).WaitAsync(TimeSpan.FromSeconds(30));

        call.IsCompleted.ShouldBeFalse();
        end.SetResult();
        await call;
    }

    private static TickerQCrumb CreateCrumb() => TickerQCrumb.Create(static (_, _) => Task.CompletedTask, isSingleAndSynchronized: false);

    private static IHost CreateHost(
        Action<TickerQCrumbOptions> register,
        Action<TickerOptionsBuilder<TimeTickerEntity, CronTickerEntity>>? configure = null,
        TickerQStartMode startMode = TickerQStartMode.Immediate)
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = Environments.Development });
        builder.Logging.ClearProviders();
        builder.Services.AddTickerQ(configure);
        builder.Services.AddCrumble().Configure(register);

        var host = builder.Build();
        host.UseTickerQ(startMode);
        return host;
    }

    private sealed class OwnJob : TimeTickerEntity<OwnJob>;
}
