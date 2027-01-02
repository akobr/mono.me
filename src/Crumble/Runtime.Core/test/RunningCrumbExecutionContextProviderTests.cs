using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Xunit;

namespace _42.Crumble.Runtime.Core.UnitTests;

/// <summary>Under which key and context a caller calls a crumb.</summary>
public class RunningCrumbExecutionContextProviderTests
{
    [Fact]
    public void Inside_a_crumb_it_is_the_running_context()
    {
        var provider = new RunningCrumbExecutionContextProvider();
        var running = new CrumbExecutionContext { ContextKey = "running" };

        using (RunningCrumbContext.Enter(running))
        {
            provider.ContextKey.ShouldBe("running");
            provider.GetExecutionContext().ShouldBeSameAs(running);
        }
    }

    [Fact]
    public void Outside_of_a_crumb_each_context_is_a_new_one_without_a_key()
    {
        var provider = new RunningCrumbExecutionContextProvider();

        var first = provider.GetExecutionContext();
        var second = provider.GetExecutionContext();

        provider.ContextKey.ShouldBeNull();
        first.ContextKey.ShouldBe(CrumbExecutionContext.DefaultContextKey);
        first.Flags.ShouldBeEmpty();
        first.Properties.ShouldBeEmpty();
        second.ShouldNotBeSameAs(first);
        second.Id.ShouldNotBe(first.Id);
    }

    [Fact]
    public void A_key_of_the_application_is_only_for_calls_outside_of_a_crumb()
    {
        var provider = new TenantProvider("tenant-a");

        provider.ContextKey.ShouldBe("tenant-a");
        provider.GetExecutionContext().ContextKey.ShouldBe("tenant-a");

        using (RunningCrumbContext.Enter(new CrumbExecutionContext { ContextKey = "running" }))
        {
            provider.ContextKey.ShouldBe("running");
            provider.GetExecutionContext().ContextKey.ShouldBe("running");
        }
    }

    [Fact]
    public void A_host_gets_it_when_it_brings_none_of_its_own()
    {
        var own = new TenantProvider("tenant-a");
        using var withoutOwn = new ServiceCollection().AddCrumbleCore().BuildServiceProvider(validateScopes: true);
        using var withOwn = new ServiceCollection().AddSingleton<ICrumbExecutionContextProvider>(own).AddCrumbleCore().BuildServiceProvider();

        withoutOwn.GetRequiredService<ICrumbExecutionContextProvider>().ShouldBeOfType<RunningCrumbExecutionContextProvider>();
        withOwn.GetRequiredService<ICrumbExecutionContextProvider>().ShouldBeSameAs(own);
    }

    private sealed class TenantProvider(string tenant) : RunningCrumbExecutionContextProvider
    {
        protected override string? GetContextKey() => tenant;
    }
}
