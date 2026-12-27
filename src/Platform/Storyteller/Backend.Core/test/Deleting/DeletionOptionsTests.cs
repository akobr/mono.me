using _42.Platform.Storyteller.Deleting;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace _42.Platform.Storyteller.Backend.Core.UnitTests.Deleting;

// Deletion:RetentionDays and Deletion:MaxRequestUnitsPerSecond (424-390): checked on start, so a value out of range
// stops the API and DbCreator before the first request.
public class DeletionOptionsTests
{
    [Fact]
    public void AddDeletionOptions_WithoutTheSection_KeepsTheDefaults()
    {
        using var provider = Build(new Dictionary<string, string?>());
        var options = provider.GetRequiredService<IOptions<DeletionOptions>>().Value;

        options.RetentionDays.ShouldBe(14);
        options.Retention.ShouldBe(TimeSpan.FromDays(14));
        options.MaxRequestUnitsPerSecond.ShouldBe(200);
        provider.GetRequiredService<IDeletionProtection>().ShouldBeOfType<NoDeletionProtection>();
        provider.GetRequiredService<TimeProvider>().ShouldBe(TimeProvider.System);
    }

    [Theory]
    [InlineData("0", "50")]
    [InlineData("365", "10000")]
    [InlineData("30", "500")]
    public void AddDeletionOptions_ValuesInTheRange_AreBound(string retentionDays, string maxRequestUnitsPerSecond)
    {
        using var provider = Build(new Dictionary<string, string?>
        {
            ["Deletion:RetentionDays"] = retentionDays,
            ["Deletion:MaxRequestUnitsPerSecond"] = maxRequestUnitsPerSecond,
        });
        var options = provider.GetRequiredService<IOptions<DeletionOptions>>().Value;

        options.RetentionDays.ShouldBe(int.Parse(retentionDays, System.Globalization.CultureInfo.InvariantCulture));
        options.MaxRequestUnitsPerSecond.ShouldBe(int.Parse(maxRequestUnitsPerSecond, System.Globalization.CultureInfo.InvariantCulture));
    }

    [Theory]
    [InlineData("Deletion:RetentionDays", "-1")]
    [InlineData("Deletion:RetentionDays", "366")]
    [InlineData("Deletion:MaxRequestUnitsPerSecond", "49")]
    [InlineData("Deletion:MaxRequestUnitsPerSecond", "10001")]
    public void AddDeletionOptions_AValueOutOfTheRange_FailsTheValidation(string key, string value)
    {
        using var provider = Build(new Dictionary<string, string?> { [key] = value });

        var exception = Should.Throw<OptionsValidationException>(() => provider.GetRequiredService<IOptions<DeletionOptions>>().Value);

        exception.Message.ShouldContain(key);
    }

    [Theory]
    [InlineData("Deletion:RetentionDays", "400")]
    [InlineData("Deletion:MaxRequestUnitsPerSecond", "49")]
    public async Task AddDeletionOptions_AValueOutOfTheRange_FailsWhenTheHostStarts(string key, string value)
    {
        // No defaults: a Deletion__* variable of the machine must not decide what this test sees.
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { DisableDefaults = true, EnvironmentName = Environments.Production });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { [key] = value });
        builder.Services.AddDeletionOptions(builder.Configuration);
        using var host = builder.Build();

        var exception = await Should.ThrowAsync<OptionsValidationException>(() => host.StartAsync(TestContext.Current.CancellationToken));

        exception.Message.ShouldContain(key);
    }

    [Fact]
    public void AddDeletionOptions_KeepsAProtectionRegisteredBefore()
    {
        var protection = new ProtectEverything();
        var services = new ServiceCollection().AddSingleton<IDeletionProtection>(protection);

        using var provider = services.AddDeletionOptions(new ConfigurationBuilder().Build()).BuildServiceProvider();

        provider.GetRequiredService<IDeletionProtection>().ShouldBeSameAs(protection);
    }

    [Fact]
    public void NoDeletionProtection_ProtectsNothing()
    {
        NoDeletionProtection.Instance.IsProtected("acme.web", out var reason).ShouldBeFalse();
        reason.ShouldBeNull();
    }

    private static ServiceProvider Build(Dictionary<string, string?> settings)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        return new ServiceCollection().AddDeletionOptions(configuration).BuildServiceProvider();
    }

    private sealed class ProtectEverything : IDeletionProtection
    {
        public bool IsProtected(string accessPointKey, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out string? reason)
        {
            reason = "The exhibition uses this target.";
            return true;
        }
    }
}
