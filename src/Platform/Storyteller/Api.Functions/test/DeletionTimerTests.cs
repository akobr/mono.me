using System.Reflection;

using _42.Platform.Storyteller.Api.Exhibitions;
using _42.Platform.Storyteller.Api.Timers;
using _42.Platform.Storyteller.Deleting;

using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace _42.Platform.Storyteller.Api.Functions.UnitTests;

// The purge's timer (spec 2026-12-06, section 13) and the protection of the exhibition: the timer runs every minute and
// gives the worker its slice; the exhibition's organization and project are never purged while they are offered.
public class DeletionTimerTests
{
    [Fact]
    public void Timer_RunsEveryMinuteUnderItsName()
    {
        var method = typeof(DeletionTimer).GetMethod(nameof(DeletionTimer.Run))!;
        var trigger = method.GetParameters()
            .Select(parameter => parameter.GetCustomAttribute<TimerTriggerAttribute>())
            .Single(attribute => attribute is not null)!;

        trigger.Schedule.ShouldBe("0 * * * * *");
        method.GetCustomAttribute<FunctionAttribute>()!.Name.ShouldBe("DeletionTimer");
    }

    [Fact]
    public async Task Timer_RunsTheWorkerForItsSlice()
    {
        var worker = new RecordingWorker();
        var timer = new DeletionTimer(worker, NullLogger<DeletionTimer>.Instance);
        using var cancellation = new CancellationTokenSource();

        await timer.Run(null!, cancellation.Token);

        worker.Slices.ShouldBe([TimeSpan.FromMinutes(4)]);
        worker.Tokens.ShouldBe([cancellation.Token]);
    }

    [Fact]
    public void AddExhibition_ProtectsTheExhibitionsOrganizationAndProject()
    {
        using var services = new ServiceCollection()
            .AddDeletionOptions(new ConfigurationBuilder().Build())
            .AddExhibition(Configuration("fourth-wall", "toons-and-tyrants", "user_01JEXHIBITIONOWNER"))
            .BuildServiceProvider();

        var protection = services.GetRequiredService<IDeletionProtection>();

        protection.ShouldBeOfType<ExhibitionDeletionProtection>();
        protection.IsProtected("fourth-wall", out var reason).ShouldBeTrue();
        reason.ShouldBe("The exhibition uses this target.");
        protection.IsProtected("fourth-wall.toons-and-tyrants", out _).ShouldBeTrue();
        protection.IsProtected("fourth-wall.backstage", out _).ShouldBeFalse();
        protection.IsProtected("fourth-wall-2", out _).ShouldBeFalse();
        protection.IsProtected("acme.toons-and-tyrants", out var none).ShouldBeFalse();
        none.ShouldBeNull();
    }

    [Fact]
    public void AddExhibition_WithoutAnExhibition_ProtectsNothing()
    {
        using var services = new ServiceCollection()
            .AddExhibition(Configuration(null, null, null))
            .AddDeletionOptions(new ConfigurationBuilder().Build())
            .BuildServiceProvider();

        var protection = services.GetRequiredService<IDeletionProtection>();

        protection.ShouldBeOfType<ExhibitionDeletionProtection>();
        protection.IsProtected("fourth-wall", out _).ShouldBeFalse();
        protection.IsProtected("fourth-wall.toons-and-tyrants", out _).ShouldBeFalse();
    }

    private static IConfiguration Configuration(string? organization, string? project, string? owner)
    {
        return new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Exhibition:Organization"] = organization,
                ["Exhibition:Project"] = project,
                ["Exhibition:Owner"] = owner,
            })
            .Build();
    }

    private sealed class RecordingWorker : IDeletionWorker
    {
        public List<TimeSpan> Slices { get; } = [];

        public List<CancellationToken> Tokens { get; } = [];

        public Task<int> RunAsync(TimeSpan slice, CancellationToken cancellationToken = default)
        {
            Slices.Add(slice);
            Tokens.Add(cancellationToken);
            return Task.FromResult(0);
        }
    }
}
