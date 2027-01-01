using Microsoft.Extensions.DependencyInjection;
using Moq;
using Orleans;
using Orleans.Runtime;
using Shouldly;
using Xunit;

namespace _42.Crumble.Runtime.Orleans.UnitTests;

/// <summary>Under which key and context a crumb is called on Orleans.</summary>
public class OrleansCrumbExecutionContextProviderTests
{
    private const string CrumbKey = "Tests.Crumb";

    public interface ITestGrain : ICrumbGrain;

    [Fact]
    public void Outside_of_a_crumb_a_context_has_what_is_in_the_request_context()
    {
        var provider = new OrleansCrumbExecutionContextProvider();
        OrleansCrumbExecutionContext.FromRequestContext().Properties["tenant"] = "a";

        try
        {
            var context = provider.GetExecutionContext();

            context.Properties["tenant"].ShouldBe("a");
            context.ContextKey.ShouldBe(CrumbExecutionContext.DefaultContextKey);
            provider.ContextKey.ShouldBeNull();
        }
        finally
        {
            RequestContext.Clear();
        }
    }

    [Fact]
    public async Task A_key_of_the_application_is_for_calls_outside_of_a_crumb_and_the_running_one_for_all_others()
    {
        var keys = new List<string>();
        var factory = new Mock<IGrainFactory>();
        factory.Setup(it => it.GetGrain(typeof(ITestGrain), Capture.In(keys))).Returns(Mock.Of<ITestGrain>());
        await using var services = new ServiceCollection()
            .AddSingleton(factory.Object)
            .AddSingleton<ICrumbExecutionContextProvider, TenantProvider>()
            .AddCrumble()
            .Configure<CrumbToGrainRegistryOptions>(static options => options.RegisterCrumb(CrumbKey, typeof(ITestGrain)))
            .BuildServiceProvider(validateScopes: true);
        var flow = services.GetRequiredService<IFlowClient>();

        await flow.ExecuteCrumbAsync(CrumbKey);

        using (RunningCrumbContext.Enter(new CrumbExecutionContext { ContextKey = "running" }))
        {
            await flow.ExecuteCrumbAsync(CrumbKey);
        }

        keys.ShouldBe(["tenant-a", "running"]);
        services.GetRequiredService<ICrumbExecutionContextProvider>().GetExecutionContext().ContextKey.ShouldBe("tenant-a");
    }

    private sealed class TenantProvider : OrleansCrumbExecutionContextProvider
    {
        protected override string? GetContextKey() => "tenant-a";
    }
}
