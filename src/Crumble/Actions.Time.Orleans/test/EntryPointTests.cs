using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Moq;
using Orleans;
using Orleans.Hosting;
using Orleans.Runtime;
using Shouldly;
using Xunit;

namespace _42.Crumble.Actions.Time.Orleans.UnitTests;

public class EntryPointTests
{
    [Fact]
    public void A_silo_gets_the_start_of_the_scheduler_once()
    {
        using var services = CreateServices().AddTimeActions().BuildServiceProvider();

        services.GetServices<ILifecycleParticipant<ISiloLifecycle>>().ShouldHaveSingleItem().ShouldBeOfType<TimeActionsBootstrap>();
        services.GetServices<IValidateOptions<TimeActionsSettings>>().ShouldHaveSingleItem();
    }

    [Fact]
    public void The_default_interval_is_ten_minutes_and_valid()
    {
        using var services = CreateServices().BuildServiceProvider();

        Should.NotThrow(() => services.GetRequiredService<IStartupValidator>().Validate());
        services.GetRequiredService<IOptions<TimeActionsSettings>>().Value.SchedulingInterval.ShouldBe(TimeSpan.FromMinutes(10));
    }

    [Theory]
    [InlineData(59)]
    [InlineData(0)]
    [InlineData(-60)]
    public void An_interval_that_is_too_short_stops_the_start_of_the_silo(int seconds)
    {
        using var services = CreateServices()
            .Configure<TimeActionsSettings>(settings => settings.SchedulingInterval = TimeSpan.FromSeconds(seconds))
            .BuildServiceProvider();

        Should.Throw<OptionsValidationException>(() => services.GetRequiredService<IStartupValidator>().Validate())
            .Message.ShouldContain("TimeActionsSettings.SchedulingInterval");
    }

    [Fact]
    public void The_shortest_interval_is_the_one_of_the_reminders()
    {
        using var services = CreateServices()
            .Configure<ReminderOptions>(static options => options.MinimumReminderPeriod = TimeSpan.FromSeconds(5))
            .Configure<TimeActionsSettings>(static settings => settings.SchedulingInterval = TimeSpan.FromSeconds(5))
            .BuildServiceProvider();

        Should.NotThrow(() => services.GetRequiredService<IStartupValidator>().Validate());
    }

    private static IServiceCollection CreateServices()
    {
        return new ServiceCollection().AddSingleton(Mock.Of<IGrainFactory>()).AddTimeActions();
    }
}
