using _42.Platform.Storyteller.Deleting;

using Microsoft.Extensions.Time.Testing;

namespace _42.Platform.Storyteller.Backend.Core.UnitTests.Deleting;

// The purge's budget: every charge waits charge / MaxRequestUnitsPerSecond seconds on the injected clock.
public class RequestUnitPacerTests
{
    [Fact]
    public async Task SpendAsync_WaitsAsLongAsTheChargeTakesAtTheBudget()
    {
        var clock = new FakeTimeProvider();
        var pacer = new RequestUnitPacer(200, clock);

        var spending = pacer.SpendAsync(100, TestContext.Current.CancellationToken);

        spending.IsCompleted.ShouldBeFalse();
        clock.Advance(TimeSpan.FromMilliseconds(499));
        spending.IsCompleted.ShouldBeFalse("100 RU take half a second at 200 RU/s");
        clock.Advance(TimeSpan.FromMilliseconds(1));
        await spending;

        pacer.TotalCharge.ShouldBe(100);
        pacer.TotalWait.ShouldBe(TimeSpan.FromMilliseconds(500));
    }

    [Fact]
    public async Task SpendAsync_AddsUpTheChargesAndTheWaits()
    {
        var clock = new FakeTimeProvider();
        var pacer = new RequestUnitPacer(10, clock);

        var first = pacer.SpendAsync(5.5, TestContext.Current.CancellationToken);
        clock.Advance(TimeSpan.FromMilliseconds(550));
        await first;
        var second = pacer.SpendAsync(20, TestContext.Current.CancellationToken);
        clock.Advance(TimeSpan.FromSeconds(1));
        second.IsCompleted.ShouldBeFalse();
        clock.Advance(TimeSpan.FromSeconds(1));
        await second;

        pacer.TotalCharge.ShouldBe(25.5);
        pacer.TotalWait.ShouldBe(TimeSpan.FromMilliseconds(2550));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-3)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public async Task SpendAsync_NothingToPayFor_ReturnsAtOnce(double charge)
    {
        var pacer = new RequestUnitPacer(200, new FakeTimeProvider());

        var spending = pacer.SpendAsync(charge, TestContext.Current.CancellationToken);

        spending.IsCompleted.ShouldBeTrue();
        await spending;
        pacer.TotalCharge.ShouldBe(0);
        pacer.TotalWait.ShouldBe(TimeSpan.Zero);
    }

    [Fact]
    public async Task SpendAsync_Cancelled_StopsWaiting()
    {
        var pacer = new RequestUnitPacer(1, new FakeTimeProvider());
        using var cancellation = new CancellationTokenSource();

        var spending = pacer.SpendAsync(1000, cancellation.Token);
        await cancellation.CancelAsync();

        await Should.ThrowAsync<OperationCanceledException>(() => spending);
    }

    [Fact]
    public void DelayOf_IsTheChargeOverTheBudget()
    {
        var pacer = new RequestUnitPacer(200);

        pacer.DelayOf(400).ShouldBe(TimeSpan.FromSeconds(2));
        pacer.DelayOf(8).ShouldBe(TimeSpan.FromMilliseconds(40));
        pacer.DelayOf(0).ShouldBe(TimeSpan.Zero);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Constructor_ABudgetBelowOne_IsRefused(int maxRequestUnitsPerSecond)
    {
        Should.Throw<ArgumentOutOfRangeException>(() => new RequestUnitPacer(maxRequestUnitsPerSecond));
    }
}
