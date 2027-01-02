using Moq;
using Orleans;
using Shouldly;
using Xunit;

namespace _42.Crumble.Events.Message.AzureStorageQueue.Orleans.UnitTests;

public class MessageProgressGrainsTests
{
    /// <summary>The key of the grain is the one of its stored state, so a change of it would lose what is left of each message.</summary>
    [Fact]
    public async Task Each_message_has_the_grain_with_its_key()
    {
        var grain = new ProgressGrain();
        var grains = new Mock<IGrainFactory>(MockBehavior.Strict);
        grains.Setup(static factory => factory.GetGrain<IMessageProgressGrain>("orders:1", null)).Returns(grain);
        var progress = new MessageProgressGrains(grains.Object);

        await progress.SaveCrumbsLeft("orders:1", ["one", "two"]);
        (await progress.GetCrumbsLeft("orders:1")).ShouldBe(["one", "two"]);
        await progress.Clear("orders:1");

        grain.Left.ShouldBeNull();
    }

    private sealed class ProgressGrain : IMessageProgressGrain
    {
        public string[]? Left { get; private set; }

        public Task<string[]?> GetCrumbsLeft() => Task.FromResult(Left);

        public Task SaveCrumbsLeft(string[] crumbKeys)
        {
            Left = crumbKeys;
            return Task.CompletedTask;
        }

        public Task Clear()
        {
            Left = null;
            return Task.CompletedTask;
        }
    }
}
