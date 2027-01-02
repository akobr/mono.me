using Microsoft.Extensions.Time.Testing;
using Shouldly;
using Xunit;

namespace _42.Crumble.Events.Message.AzureStorageQueue.UnitTests;

public class MessageProgressInMemoryTests
{
    private static readonly TimeSpan VisibilityTimeout = TimeSpan.FromMinutes(15);

    private readonly FakeTimeProvider _clock = new();
    private readonly MessageProgressInMemory _progress;

    public MessageProgressInMemoryTests()
    {
        _progress = new MessageProgressInMemory(VisibilityTimeout, _clock);
    }

    [Fact]
    public async Task What_is_saved_last_for_a_message_is_kept_until_it_is_cleared()
    {
        (await _progress.GetCrumbsLeft("orders:1")).ShouldBeNull();

        await _progress.SaveCrumbsLeft("orders:1", ["one", "two"]);
        await _progress.SaveCrumbsLeft("orders:2", ["three"]);
        await _progress.SaveCrumbsLeft("orders:1", ["two"]);
        (await _progress.GetCrumbsLeft("orders:1")).ShouldBe(["two"]);

        // that no crumb is left is something else than a message that nothing is known of
        await _progress.SaveCrumbsLeft("orders:1", []);
        (await _progress.GetCrumbsLeft("orders:1")).ShouldBeEmpty();
        await _progress.Clear("orders:1");
        (await _progress.GetCrumbsLeft("orders:1")).ShouldBeNull();
        (await _progress.GetCrumbsLeft("orders:2")).ShouldBe(["three"]);
    }

    [Fact]
    public async Task A_message_that_does_not_come_again_is_forgotten_a_day_after_it_should_have()
    {
        await _progress.SaveCrumbsLeft("orders:taken", ["one"]);
        await _progress.SaveCrumbsLeft("orders:saved again", ["one", "two"]);
        _clock.Advance(TimeSpan.FromHours(2));
        await _progress.SaveCrumbsLeft("orders:saved again", ["two"]);
        _clock.Advance(VisibilityTimeout + TimeSpan.FromHours(22));

        // it can still come, from a long backlog
        await _progress.SaveCrumbsLeft("orders:other", ["three"]);
        (await _progress.GetCrumbsLeft("orders:taken")).ShouldBe(["one"]);

        _clock.Advance(TimeSpan.FromHours(1));
        await _progress.SaveCrumbsLeft("orders:another", ["three"]);
        (await _progress.GetCrumbsLeft("orders:taken")).ShouldBeNull();
        (await _progress.GetCrumbsLeft("orders:saved again")).ShouldBe(["two"]);
        (await _progress.GetCrumbsLeft("orders:other")).ShouldBe(["three"]);
    }
}
