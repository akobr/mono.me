using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Shouldly;
using Xunit;

namespace _42.Crumble.Events.Time.UnitTests;

public class RegistrationTests
{
    /// <summary>A second scheduler would start each crumb a second time.</summary>
    [Fact]
    public void An_application_has_one_scheduler_also_when_it_is_added_twice()
    {
        var services = new ServiceCollection().AddTimeEventsScheduler().AddTimeEventsScheduler();

        services.Where(static service => service.ServiceType == typeof(IHostedService))
            .ShouldHaveSingleItem().ImplementationType.ShouldBe(typeof(TimeEventsScheduler));
        services.Where(static service => service.ServiceType == typeof(TimeProvider))
            .ShouldHaveSingleItem().ImplementationInstance.ShouldBe(TimeProvider.System);
    }

    /// <summary>An application references the package of its host, which has the only public registration.</summary>
    [Fact]
    public void Nothing_in_the_shared_assembly_is_for_users_or_of_one_host()
    {
        typeof(TimeEventsScheduler).Assembly.GetExportedTypes().ShouldBeEmpty();

        var assemblies = Directory.GetFiles(AppContext.BaseDirectory, "*.dll").Select(static path => Path.GetFileName(path)!).ToList();
        assemblies.ShouldContain("42.Crumble.Events.Time.dll");
        assemblies.ShouldNotContain(static name => name.Contains("Orleans", StringComparison.OrdinalIgnoreCase));
        assemblies.ShouldNotContain(static name => name.Contains("TickerQ", StringComparison.OrdinalIgnoreCase));
    }
}
