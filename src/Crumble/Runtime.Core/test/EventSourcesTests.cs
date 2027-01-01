using Microsoft.Extensions.Hosting;
using Moq;
using Shouldly;
using Xunit;

namespace _42.Crumble.Runtime.Core.UnitTests;

/// <summary>How the events of a host of one process stop together.</summary>
public sealed class EventSourcesTests : IDisposable
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

    private readonly CancellationTokenSource _application = new();
    private readonly EventSources _sources;

    public EventSourcesTests()
    {
        _sources = new EventSources(Mock.Of<IHostApplicationLifetime>(lifetime => lifetime.ApplicationStopping == _application.Token));
    }

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _sources.Dispose();
        _application.Dispose();
    }

    [Fact]
    public void The_signal_of_the_application_reaches_the_sources()
    {
        _sources.Stopping.IsCancellationRequested.ShouldBeFalse();

        _application.Cancel();

        _sources.Stopping.IsCancellationRequested.ShouldBeTrue();
    }

    /// <summary>What listens to the signal of the application can wait for long, for example for a load balancer.</summary>
    [Fact]
    public async Task The_first_source_that_stops_stops_the_others_without_the_code_of_the_application()
    {
        var hasRun = false;
        _application.Token.Register(() => hasRun = true);

        await _sources.BeginStopAsync();

        _sources.Stopping.IsCancellationRequested.ShouldBeTrue();
        hasRun.ShouldBeFalse();
    }

    [Fact]
    public async Task The_stop_waits_until_all_sources_have_settled_what_they_took()
    {
        var (first, second) = (new TaskCompletionSource(), new TaskCompletionSource());
        _sources.Add(first.Task);
        _sources.Add(second.Task);

        var stop = _sources.StopAsync(Cancellation);
        _sources.Stopping.IsCancellationRequested.ShouldBeTrue();
        first.SetException(new InvalidOperationException("It has logged this itself."));
        await Task.Delay(TimeSpan.FromMilliseconds(100), Cancellation);
        stop.IsCompleted.ShouldBeFalse();

        second.SetResult();
        await stop.WaitAsync(Limit, Cancellation);
    }

    [Fact]
    public async Task The_stop_waits_only_as_long_as_it_may()
    {
        _sources.Add(new TaskCompletionSource().Task);
        using var limit = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));

        await _sources.StopAsync(limit.Token).WaitAsync(Limit, Cancellation);
    }

    [Fact]
    public void Without_a_source_the_stop_is_over_at_once()
    {
        _sources.StopAsync(Cancellation).IsCompletedSuccessfully.ShouldBeTrue();
        _sources.Stopping.IsCancellationRequested.ShouldBeTrue();
    }

    [Fact]
    public void Services_that_are_disposed_without_a_stop_give_the_signal_too()
    {
        _sources.Dispose();

        _sources.Stopping.IsCancellationRequested.ShouldBeTrue();
    }
}
