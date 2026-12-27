using System.Reflection;

using _42.Platform.Storyteller.Api.Exhibitions;
using _42.Platform.Storyteller.Api.Timers;
using _42.Platform.Storyteller.Deleting;

using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace _42.Platform.Storyteller.Api.Functions.UnitTests;

// The purge's timer (spec 2026-12-06, section 13), its settings and the protection of the exhibition: the timer runs every
// minute and gives the worker its slice; a setting out of its range stops the API at the start; the exhibition's
// organization and project are never purged while they are offered.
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

    // A deployment that pins the exhibition starts without its project (AddExhibition with the own configuration): the
    // purge and the routes protect every project of the organization from the first request.
    [Fact]
    public void AddExhibition_WithThePinsAlone_ProtectsEveryProjectOfTheOrganization()
    {
        using var services = new ServiceCollection()
            .AddDeletionOptions(new ConfigurationBuilder().Build())
            .AddExhibition(Configuration("fourth-wall", null, "user_01JEXHIBITIONOWNER"), ownConfigurationEnabled: true)
            .BuildServiceProvider();

        var protection = services.GetRequiredService<IDeletionProtection>();

        protection.IsProtected("fourth-wall", out _).ShouldBeTrue();
        protection.IsProtected("fourth-wall.toons-and-tyrants", out _).ShouldBeTrue();
        protection.IsProtected("fourth-wall-2.web", out _).ShouldBeFalse();
    }

    // The API's own registration of the purge (Program.cs: AddCosmosDbAnnotations) checks its settings when the host starts,
    // so a value out of the range stops the API before its first request (spec 424-390, sections 2 and 16).
    [Theory]
    [InlineData("Deletion:RetentionDays", "-1")]
    [InlineData("Deletion:RetentionDays", "366")]
    [InlineData("Deletion:MaxRequestUnitsPerSecond", "49")]
    [InlineData("Deletion:MaxRequestUnitsPerSecond", "10001")]
    public async Task ApiRegistrations_ASettingOfThePurgeOutOfTheRange_StopsTheStart(string key, string value)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [key] = value })
            .Build();
        using var host = new HostBuilder()
            .ConfigureServices(services => services.AddLogging().AddCosmosDbAnnotations(configuration, "cosmos"))
            .Build();

        var exception = await Should.ThrowAsync<OptionsValidationException>(() => host.StartAsync(TestContext.Current.CancellationToken));

        exception.Message.ShouldContain(key, Case.Sensitive);
    }

    [Fact]
    public async Task ApiRegistrations_TheDefaultsOfThePurge_Start()
    {
        var configuration = new ConfigurationBuilder().Build();
        using var host = new HostBuilder()
            .ConfigureServices(services => services.AddLogging().AddCosmosDbAnnotations(configuration, "cosmos"))
            .Build();

        await host.StartAsync(TestContext.Current.CancellationToken);

        var options = host.Services.GetRequiredService<IOptions<DeletionOptions>>().Value;
        options.RetentionDays.ShouldBe(14);
        options.MaxRequestUnitsPerSecond.ShouldBe(200);
        await host.StopAsync(TestContext.Current.CancellationToken);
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
