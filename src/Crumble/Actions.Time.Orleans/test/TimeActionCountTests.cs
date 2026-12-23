using _42.Crumble.Testing;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Orleans.Runtime;
using Orleans.Timers;
using Shouldly;
using Xunit;

namespace _42.Crumble.Actions.Time.Orleans.UnitTests;

/// <summary>Each run of a time action is in the metric <c>crumble.actions</c> once.</summary>
public sealed class TimeActionCountTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 12, 24, 12, 0, 30, DateTimeKind.Utc);

    private readonly MetricRecorder _runs = new(Telemetry.Actions);

    public void Dispose() => _runs.Dispose();

    [Fact]
    public async Task Each_occurrence_that_completes_is_one_success()
    {
        await TickAsync("*/5 * * * *", static () => Task.CompletedTask);

        _runs.Outcomes.ShouldBe(["success", "success"]);
    }

    [Fact]
    public async Task An_occurrence_that_fails_is_one_failure()
    {
        var failure = new InvalidOperationException("crumb");

        (await Should.ThrowAsync<InvalidOperationException>(() => TickAsync("0 12 * * *", () => throw failure))).ShouldBeSameAs(failure);

        _runs.Outcomes.ShouldBe(["failure"]);
    }

    /// <summary>One tick of the reminder of the scheduler, which looks at the last ten minutes.</summary>
    private static Task TickAsync(string cron, Func<Task> crumb)
    {
        var action = new ActionModel<TimeActionAttribute, DateTime>
        {
            CrumbKey = "Tests.Crumb",
            Action = new TimeActionAttribute(cron),
            Executor = (_, _) => crumb(),
        };
        var state = new Mock<IPersistentState<SchedulerState>>();
        state.SetupProperty(static mock => mock.State, new SchedulerState(null));

        var scheduler = new TimeActionsSchedulerGrain(
            Mock.Of<IActionRegistry>(registry => registry.GetActions<TimeActionAttribute, DateTime>() == new[] { action }),
            Mock.Of<IReminderRegistry>(),
            state.Object,
            Mock.Of<IGrainContext>(),
            Mock.Of<IServiceProvider>(),
            NullLogger<TimeActionsSchedulerGrain>.Instance);

        return scheduler.ReceiveReminder("TimeActionsScheduling", new TickStatus(Now, TimeSpan.FromMinutes(10), Now));
    }
}
