using Azure.Core;
using Azure.Storage.Queues;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Shouldly;
using Xunit;

namespace _42.Crumble.Events.Message.AzureStorageQueue.IntegrationTests;

/// <summary>The messages of an application that stops, whose TickerQ is stopped, or that is too slow for them.</summary>
public class ApplicationTests(AzuriteFixture azurite) : QueueTest, IClassFixture<AzuriteFixture>
{
    [Fact]
    public async Task An_application_waits_for_the_crumbs_of_its_messages_and_settles_them_before_it_stops()
    {
        var queue = azurite.Queues.GetQueueClient("stopping");
        await queue.SendMessageAsync("text", Cancellation);

        // longer than this test, or the wait for the crumb would end before the crumb does
        await using var application = await QueueApplication.StartAsync(azurite, static settings => settings.VisibilityTimeout = TimeSpan.FromMinutes(1));
        await WaitForRun(nameof(QueueCrumbs.Interrupted));
        var stop = application.StopAsync();
        await Task.Delay(TimeSpan.FromMilliseconds(500), Cancellation);
        stop.IsCompleted.ShouldBeFalse();

        QueueCrumbs.InterruptedEnd.SetResult();
        await stop;

        (await CountOf(queue)).ShouldBe(0);
        RunsOf(nameof(QueueCrumbs.Uninterrupted)).ShouldBe(["text"]);
        RunsOf(nameof(QueueCrumbs.Interrupted)).ShouldBe(["text"]);
    }

    /// <summary>This is its only delivery. A crumb that is refused would count as failed, and the message would be poison.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_message_that_is_on_its_way_when_the_stop_begins_runs_its_crumb(bool servicesStopAtOnce)
    {
        var queue = azurite.Queues.GetQueueClient("answered");
        await queue.CreateIfNotExistsAsync(cancellationToken: Cancellation);
        var text = $"stop at once: {servicesStopAtOnce}";
        await queue.SendMessageAsync(text, Cancellation);
        var answer = new LateAnswer();
        var options = new QueueClientOptions();
        options.AddPolicy(answer, HttpPipelinePosition.PerCall);

        await using var application = await QueueApplication.StartAsync(
            azurite,
            static settings => settings.MaxDequeueCount = 1,
            services => services
                .AddSingleton(new QueueServiceClient(azurite.ConnectionString, options))
                .Configure<HostOptions>(host => host.ServicesStopConcurrently = servicesStopAtOnce));
        await answer.Sent.WaitAsync(TimeSpan.FromSeconds(30), Cancellation);
        var stop = application.StopAsync();
        await Task.Delay(TimeSpan.FromMilliseconds(200), Cancellation);
        answer.Arrive();
        await stop;

        RunsOf(nameof(AnsweredCrumbs.Answered)).ShouldContain(text);
        (await CountOf(queue)).ShouldBe(0);
        (await azurite.Queues.GetQueueClient("answered-poison").ExistsAsync(Cancellation)).Value.ShouldBeFalse();
    }

    [Fact]
    public async Task Nothing_is_received_while_TickerQ_is_stopped()
    {
        var queue = azurite.Queues.GetQueueClient("paused");
        await queue.CreateAsync(cancellationToken: Cancellation);
        await using var application = await QueueApplication.StartAsync(azurite);

        await application.TickerQ.StopAsync();
        await Task.Delay(TimeSpan.FromMilliseconds(300), Cancellation); // a poll can have begun before
        await queue.SendMessageAsync("text", Cancellation);
        await Task.Delay(TimeSpan.FromSeconds(1), Cancellation);

        // no delivery is lost, and the message is not hidden
        (await queue.PeekMessagesAsync(1, Cancellation)).Value.ShouldHaveSingleItem().DequeueCount.ShouldBe(0);

        await application.TickerQ.StartAsync();
        await WaitForCount(queue, 0);
        RunsOf(nameof(PausedCrumbs.Paused)).ShouldBe(["text"]);
    }

    [Fact]
    public async Task Messages_that_wait_too_long_for_a_synchronised_crumb_do_not_hold_up_the_next_ones()
    {
        var queue = azurite.Queues.GetQueueClient("pile");
        await queue.CreateAsync(cancellationToken: Cancellation);
        var texts = Enumerable.Range(0, 40).Select(static number => $"text {number}").ToArray();

        foreach (var text in texts)
        {
            await queue.SendMessageAsync(text, Cancellation);
        }

        await using var application = await QueueApplication.StartAsync(azurite, static settings => (settings.BatchSize, settings.MaxDequeueCount) = (16, 5));
        await WaitForCount(queue, 0);

        // a run for a delivery that is over would take the time of a new one, until all messages end in the poison queue
        (await azurite.Queues.GetQueueClient("pile-poison").ExistsAsync(Cancellation)).Value.ShouldBeFalse();
        RunsOf(nameof(PiledCrumbs.Piled)).Distinct().ShouldBe(texts, ignoreOrder: true);
    }
}
