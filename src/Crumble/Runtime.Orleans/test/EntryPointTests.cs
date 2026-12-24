using Microsoft.Extensions.DependencyInjection;
using Moq;
using Orleans;
using Shouldly;
using Xunit;

namespace _42.Crumble.Runtime.Orleans.UnitTests;

public class EntryPointTests
{
    private const string CrumbKey = "Tests.Crumb";

    public interface ITestGrain : ICrumbGrain;

    [Fact]
    public void The_flow_client_can_be_injected()
    {
        using var services = CreateServices(Mock.Of<IGrainFactory>()).BuildServiceProvider(validateScopes: true);

        services.GetRequiredService<IFlowClient>().ShouldBeOfType<OrleansFlowClient>();
    }

    [Fact]
    public void A_flow_client_of_the_application_stays()
    {
        var own = Mock.Of<IFlowClient>();
        using var services = new ServiceCollection().AddSingleton(own).AddCrumble().BuildServiceProvider();

        services.GetRequiredService<IFlowClient>().ShouldBeSameAs(own);
    }

    [Fact]
    public void The_trigger_registry_is_empty_without_triggers()
    {
        using var services = new ServiceCollection().AddCrumble().BuildServiceProvider(validateScopes: true);

        services.GetRequiredService<IActionRegistry>().GetActions<TimeActionAttribute, DateTime>().ShouldBeEmpty();
    }

    [Fact]
    public void A_trigger_registry_of_the_application_stays()
    {
        var own = Mock.Of<IActionRegistry>();
        using var services = new ServiceCollection().AddSingleton(own).AddCrumble().BuildServiceProvider();

        services.GetRequiredService<IActionRegistry>().ShouldBeSameAs(own);
    }

    [Fact]
    public void A_host_without_orleans_can_be_built()
    {
        var options = new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true };

        Should.NotThrow(() => new ServiceCollection().AddLogging().AddCrumble().BuildServiceProvider(options).Dispose());
    }

    [Fact]
    public void All_crumbs_of_a_host_share_the_guard_of_the_journal()
    {
        using var services = CreateServices(Mock.Of<IGrainFactory>()).BuildServiceProvider(validateScopes: true);
        using var first = services.CreateScope();
        using var second = services.CreateScope();

        second.ServiceProvider.GetRequiredService<JournalGuard>().ShouldBeSameAs(first.ServiceProvider.GetRequiredService<JournalGuard>());
    }

    [Fact]
    public async Task The_flow_client_follows_a_scoped_context_provider_of_the_application()
    {
        var grain = new Mock<ITestGrain>();
        var factory = new Mock<IGrainFactory>(MockBehavior.Strict);
        factory.Setup(it => it.GetGrain(typeof(ITestGrain), "tenant-a")).Returns(grain.Object);

        var services = new ServiceCollection().AddScoped<ICrumbExecutionContextProvider>(static _ => CrumbExecutionContextProvider.FromContextKey("tenant-a"));
        await using var provider = CreateServices(factory.Object, services).BuildServiceProvider(validateScopes: true);
        await using var scope = provider.CreateAsyncScope();

        await scope.ServiceProvider.GetRequiredService<IFlowClient>().ExecuteCrumbAsync(CrumbKey);

        grain.Verify(static it => it.ExecuteCrumb(), Times.Once);
    }

    private static IServiceCollection CreateServices(IGrainFactory factory, IServiceCollection? services = null)
    {
        return (services ?? new ServiceCollection())
            .AddSingleton(factory)
            .AddCrumble()
            .Configure<CrumbToGrainRegistryOptions>(static options => options.RegisterCrumb(CrumbKey, typeof(ITestGrain)));
    }
}
