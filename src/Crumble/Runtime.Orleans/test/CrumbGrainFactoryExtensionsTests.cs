using Moq;
using Orleans;
using Shouldly;
using Xunit;

namespace _42.Crumble.Runtime.Orleans.UnitTests;

/// <summary>The key of a crumb's grain. That a lookup is remembered needs real grain references, see the cluster tests.</summary>
public class CrumbGrainFactoryExtensionsTests
{
    public interface ITestGrain : ICrumbGrain;

    [Theory]
    [InlineData("tenant-a", "tenant-a")]
    [InlineData(null, "default")]
    public void The_grain_key_is_the_context_key_of_the_caller(string? contextKey, string expected)
    {
        var provider = Mock.Of<ICrumbExecutionContextProvider>(it => it.ContextKey == contextKey);
        var grain = Mock.Of<ITestGrain>();
        var factory = Mock.Of<IGrainFactory>(it =>
            it.GetGrain<ITestGrain>(expected, null) == grain
            && it.GetGrain(typeof(ITestGrain), expected) == grain);

        factory.GetCrumbGrain<ITestGrain>(provider).ShouldBeSameAs(grain);
        factory.GetCrumbGrain(typeof(ITestGrain), provider).ShouldBeSameAs(grain);
    }

    [Fact]
    public void Without_a_provider_the_grain_key_is_default()
    {
        var grain = Mock.Of<ITestGrain>();
        var factory = Mock.Of<IGrainFactory>(it => it.GetGrain<ITestGrain>("default", null) == grain);

        factory.GetCrumbGrain<ITestGrain>(null).ShouldBeSameAs(grain);
    }

    [Fact]
    public void The_key_is_read_for_each_call()
    {
        var provider = new Mock<ICrumbExecutionContextProvider>();
        provider.SetupSequence(it => it.ContextKey).Returns("tenant-a").Returns("tenant-b");
        var factory = new Mock<IGrainFactory>();
        factory.Setup(it => it.GetGrain<ITestGrain>(It.IsAny<string>(), null)).Returns(Mock.Of<ITestGrain>());

        factory.Object.GetCrumbGrain<ITestGrain>(provider.Object);
        factory.Object.GetCrumbGrain<ITestGrain>(provider.Object);

        factory.Verify(it => it.GetGrain<ITestGrain>("tenant-a", null), Times.Once);
        factory.Verify(it => it.GetGrain<ITestGrain>("tenant-b", null), Times.Once);
    }

    [Fact]
    public void A_failed_lookup_is_tried_again()
    {
        var grain = Mock.Of<ITestGrain>();
        var factory = new Mock<IGrainFactory>();
        factory.SetupSequence(it => it.GetGrain<ITestGrain>("default", null))
            .Throws(new ArgumentException("Could not find an implementation"))
            .Returns(grain);

        Should.Throw<ArgumentException>(() => factory.Object.GetCrumbGrain<ITestGrain>(null));
        factory.Object.GetCrumbGrain<ITestGrain>(null).ShouldBeSameAs(grain);
    }
}
