using _42.Platform.Storyteller.ChangeEvents;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace _42.Platform.Storyteller.Backend.Core.UnitTests.ChangeEvents;

// The section ChangeEvents: off by default, every setting bound and kept within its bounds, which the host checks at
// its start.
public class ChangeEventsOptionsTests
{
    private const string Section = "ChangeEvents";

    [Fact]
    public void AddChangeEvents_WithoutTheSection_KeepsTheFeatureOffWithTheDefaults()
    {
        using var provider = Build([]);
        var options = provider.GetRequiredService<IOptions<ChangeEventsOptions>>().Value;

        options.Enabled.ShouldBeFalse();
        options.RecordRetentionHours.ShouldBe(168);
        options.RecordRetention.ShouldBe(TimeSpan.FromDays(7));
        options.EventRetentionHours.ShouldBe(168);
        options.EventRetention.ShouldBe(TimeSpan.FromDays(7));
        options.DefaultWatchWaitSeconds.ShouldBe(25);
        options.MaxWatchWaitSeconds.ShouldBe(60);
        options.WatchPollIntervalMilliseconds.ShouldBe(2_000);
        options.MaxEventsPerPage.ShouldBe(100);
        options.MaxConcurrentWatchesPerProject.ShouldBe(10);
        options.Webhooks.MaxPerProject.ShouldBe(10);
        options.Webhooks.AllowPrivateNetworks.ShouldBeFalse();
        options.Webhooks.TimeoutSeconds.ShouldBe(10);
        options.Webhooks.MaxAttempts.ShouldBe(9);
        options.Webhooks.DisableAfterFailedDeliveries.ShouldBe(5);
        options.Webhooks.SecretGraceHours.ShouldBe(24);
        options.Webhooks.MaxEventsPerDelivery.ShouldBe(100);
        options.EventGrid.Endpoint.ShouldBeNull();
        options.EventGrid.Key.ShouldBeNull();
        options.EventGrid.IsConfigured.ShouldBeFalse();
        provider.GetRequiredService<TimeProvider>().ShouldBe(TimeProvider.System);
        provider.GetRequiredService<ChangeEventMapper>().ShouldNotBeNull();
    }

    [Fact]
    public void AddChangeEvents_BindsTheSection()
    {
        using var provider = Build(new Dictionary<string, string?>
        {
            [$"{Section}:Enabled"] = "true",
            [$"{Section}:RecordRetentionHours"] = "48",
            [$"{Section}:EventRetentionHours"] = "72",
            [$"{Section}:DefaultWatchWaitSeconds"] = "10",
            [$"{Section}:MaxWatchWaitSeconds"] = "30",
            [$"{Section}:WatchPollIntervalMilliseconds"] = "1500",
            [$"{Section}:MaxEventsPerPage"] = "50",
            [$"{Section}:MaxConcurrentWatchesPerProject"] = "4",
            [$"{Section}:Webhooks:MaxPerProject"] = "3",
            [$"{Section}:Webhooks:AllowPrivateNetworks"] = "true",
            [$"{Section}:Webhooks:TimeoutSeconds"] = "5",
            [$"{Section}:Webhooks:MaxAttempts"] = "4",
            [$"{Section}:Webhooks:DisableAfterFailedDeliveries"] = "2",
            [$"{Section}:Webhooks:SecretGraceHours"] = "12",
            [$"{Section}:Webhooks:MaxEventsPerDelivery"] = "25",
            [$"{Section}:EventGrid:Endpoint"] = "https://topic.westeurope-1.eventgrid.azure.net/api/events",
            [$"{Section}:EventGrid:Key"] = "topic-key",
        });
        var options = provider.GetRequiredService<IOptions<ChangeEventsOptions>>().Value;

        options.Enabled.ShouldBeTrue();
        options.RecordRetentionHours.ShouldBe(48);
        options.RecordRetention.ShouldBe(TimeSpan.FromHours(48));
        options.EventRetentionHours.ShouldBe(72);
        options.DefaultWatchWaitSeconds.ShouldBe(10);
        options.MaxWatchWaitSeconds.ShouldBe(30);
        options.WatchPollIntervalMilliseconds.ShouldBe(1_500);
        options.MaxEventsPerPage.ShouldBe(50);
        options.MaxConcurrentWatchesPerProject.ShouldBe(4);
        options.Webhooks.MaxPerProject.ShouldBe(3);
        options.Webhooks.AllowPrivateNetworks.ShouldBeTrue();
        options.Webhooks.TimeoutSeconds.ShouldBe(5);
        options.Webhooks.MaxAttempts.ShouldBe(4);
        options.Webhooks.DisableAfterFailedDeliveries.ShouldBe(2);
        options.Webhooks.SecretGraceHours.ShouldBe(12);
        options.Webhooks.MaxEventsPerDelivery.ShouldBe(25);
        options.EventGrid.Endpoint.ShouldBe("https://topic.westeurope-1.eventgrid.azure.net/api/events");
        options.EventGrid.Key.ShouldBe("topic-key");
        options.EventGrid.IsConfigured.ShouldBeTrue();
    }

    // The ends of every range are allowed.
    [Theory]
    [InlineData("RecordRetentionHours", "24")]
    [InlineData("RecordRetentionHours", "720")]
    [InlineData("EventRetentionHours", "48")]
    [InlineData("EventRetentionHours", "720")]
    [InlineData("DefaultWatchWaitSeconds", "0")]
    [InlineData("DefaultWatchWaitSeconds", "60")]
    [InlineData("MaxWatchWaitSeconds", "25")]
    [InlineData("MaxWatchWaitSeconds", "120")]
    [InlineData("WatchPollIntervalMilliseconds", "1000")]
    [InlineData("WatchPollIntervalMilliseconds", "10000")]
    [InlineData("MaxEventsPerPage", "1")]
    [InlineData("MaxEventsPerPage", "500")]
    [InlineData("MaxConcurrentWatchesPerProject", "1")]
    [InlineData("MaxConcurrentWatchesPerProject", "100")]
    [InlineData("Webhooks:MaxPerProject", "1")]
    [InlineData("Webhooks:MaxPerProject", "100")]
    [InlineData("Webhooks:TimeoutSeconds", "1")]
    [InlineData("Webhooks:TimeoutSeconds", "30")]
    [InlineData("Webhooks:MaxAttempts", "1")]
    [InlineData("Webhooks:MaxAttempts", "9")]
    [InlineData("Webhooks:DisableAfterFailedDeliveries", "1")]
    [InlineData("Webhooks:DisableAfterFailedDeliveries", "100")]
    [InlineData("Webhooks:SecretGraceHours", "0")]
    [InlineData("Webhooks:SecretGraceHours", "168")]
    [InlineData("Webhooks:MaxEventsPerDelivery", "1")]
    [InlineData("Webhooks:MaxEventsPerDelivery", "500")]
    [InlineData("EventGrid:Endpoint", "")]
    [InlineData("EventGrid:Endpoint", "https://topic.westeurope-1.eventgrid.azure.net/api/events")]
    [InlineData("EventGrid:Endpoint", "http://localhost:7071/api/events")]
    [InlineData("EventGrid:Endpoint", "http://127.0.0.1:6500/api/events")]
    public void AddChangeEvents_AcceptsTheEndsOfEveryRange(string setting, string value)
    {
        using var provider = Build(new Dictionary<string, string?> { [$"{Section}:{setting}"] = value });

        Should.NotThrow(() => provider.GetRequiredService<IOptions<ChangeEventsOptions>>().Value);
    }

    // The value just outside every range is refused, with the setting named; an Event Grid endpoint over http only for a
    // local emulator, as the topic's key would go in clear with every page.
    [Theory]
    [InlineData("RecordRetentionHours", "23", "ChangeEvents:RecordRetentionHours")]
    [InlineData("RecordRetentionHours", "721", "ChangeEvents:RecordRetentionHours")]
    [InlineData("EventRetentionHours", "47", "ChangeEvents:EventRetentionHours")]
    [InlineData("EventRetentionHours", "721", "ChangeEvents:EventRetentionHours")]
    [InlineData("DefaultWatchWaitSeconds", "-1", "ChangeEvents:DefaultWatchWaitSeconds")]
    [InlineData("DefaultWatchWaitSeconds", "61", "ChangeEvents:DefaultWatchWaitSeconds")]
    [InlineData("MaxWatchWaitSeconds", "0", "ChangeEvents:MaxWatchWaitSeconds")]
    [InlineData("MaxWatchWaitSeconds", "121", "ChangeEvents:MaxWatchWaitSeconds")]
    [InlineData("WatchPollIntervalMilliseconds", "999", "ChangeEvents:WatchPollIntervalMilliseconds")]
    [InlineData("WatchPollIntervalMilliseconds", "10001", "ChangeEvents:WatchPollIntervalMilliseconds")]
    [InlineData("MaxEventsPerPage", "0", "ChangeEvents:MaxEventsPerPage")]
    [InlineData("MaxEventsPerPage", "501", "ChangeEvents:MaxEventsPerPage")]
    [InlineData("MaxConcurrentWatchesPerProject", "0", "ChangeEvents:MaxConcurrentWatchesPerProject")]
    [InlineData("MaxConcurrentWatchesPerProject", "101", "ChangeEvents:MaxConcurrentWatchesPerProject")]
    [InlineData("Webhooks:MaxPerProject", "0", "ChangeEvents:Webhooks")]
    [InlineData("Webhooks:MaxPerProject", "101", "ChangeEvents:Webhooks")]
    [InlineData("Webhooks:TimeoutSeconds", "0", "ChangeEvents:Webhooks")]
    [InlineData("Webhooks:TimeoutSeconds", "31", "ChangeEvents:Webhooks")]
    [InlineData("Webhooks:MaxAttempts", "0", "ChangeEvents:Webhooks")]
    [InlineData("Webhooks:MaxAttempts", "10", "ChangeEvents:Webhooks")]
    [InlineData("Webhooks:DisableAfterFailedDeliveries", "0", "ChangeEvents:Webhooks")]
    [InlineData("Webhooks:DisableAfterFailedDeliveries", "101", "ChangeEvents:Webhooks")]
    [InlineData("Webhooks:SecretGraceHours", "-1", "ChangeEvents:Webhooks")]
    [InlineData("Webhooks:SecretGraceHours", "169", "ChangeEvents:Webhooks")]
    [InlineData("Webhooks:MaxEventsPerDelivery", "0", "ChangeEvents:Webhooks")]
    [InlineData("Webhooks:MaxEventsPerDelivery", "501", "ChangeEvents:Webhooks")]
    [InlineData("EventGrid:Endpoint", "topic.westeurope-1.eventgrid.azure.net", "ChangeEvents:EventGrid:Endpoint")]
    [InlineData("EventGrid:Endpoint", "/api/events", "ChangeEvents:EventGrid:Endpoint")]
    [InlineData("EventGrid:Endpoint", "ftp://topic.example.com/api/events", "ChangeEvents:EventGrid:Endpoint")]
    [InlineData("EventGrid:Endpoint", "http://topic.westeurope-1.eventgrid.azure.net/api/events", "ChangeEvents:EventGrid:Endpoint")]
    [InlineData("EventGrid:Endpoint", "http://10.0.0.4/api/events", "ChangeEvents:EventGrid:Endpoint")]
    public void AddChangeEvents_RefusesAValueOutOfRange(string setting, string value, string named)
    {
        using var provider = Build(new Dictionary<string, string?> { [$"{Section}:{setting}"] = value });

        var exception = Should.Throw<OptionsValidationException>(() => provider.GetRequiredService<IOptions<ChangeEventsOptions>>().Value);

        exception.Message.ShouldContain(named);
        exception.Message.ShouldContain(setting.Split(':')[^1]);
    }

    // The default wait is bounded by the maximum, also by a lowered one.
    [Theory]
    [InlineData("20", "20", true)]
    [InlineData("20", "21", false)]
    [InlineData("5", null, false)]
    public void AddChangeEvents_KeepsTheDefaultWaitWithinTheMaximum(string maxWait, string? defaultWait, bool valid)
    {
        var settings = new Dictionary<string, string?> { [$"{Section}:MaxWatchWaitSeconds"] = maxWait };

        if (defaultWait is not null)
        {
            settings[$"{Section}:DefaultWatchWaitSeconds"] = defaultWait;
        }

        using var provider = Build(settings);

        if (valid)
        {
            provider.GetRequiredService<IOptions<ChangeEventsOptions>>().Value.DefaultWatchWaitSeconds.ShouldBe(int.Parse(defaultWait!));
        }
        else
        {
            Should.Throw<OptionsValidationException>(() => provider.GetRequiredService<IOptions<ChangeEventsOptions>>().Value)
                .Message.ShouldContain("ChangeEvents:DefaultWatchWaitSeconds");
        }
    }

    // A wrong setting stops the host before it serves anything, not at the first write that needs the options.
    [Fact]
    public async Task AddChangeEvents_ValueOutOfRange_StopsTheHostAtItsStart()
    {
        // No defaults: a ChangeEvents__* variable of the machine must not decide what this test sees.
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { DisableDefaults = true, EnvironmentName = Environments.Production });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            [$"{Section}:Enabled"] = "true",
            [$"{Section}:RecordRetentionHours"] = "1",
        });
        builder.Services.AddChangeEvents(builder.Configuration);
        using var host = builder.Build();

        var exception = await Should.ThrowAsync<OptionsValidationException>(() => host.StartAsync(TestContext.Current.CancellationToken));

        exception.Message.ShouldContain("ChangeEvents:RecordRetentionHours must be between 24 and 720");
    }

    // A second call, or a registration made before it, keeps the time provider the host has.
    [Fact]
    public void AddChangeEvents_KeepsARegisteredTimeProvider()
    {
        var timeProvider = new FixedTimeProvider();
        var services = new ServiceCollection().AddSingleton<TimeProvider>(timeProvider);
        var configuration = new ConfigurationBuilder().Build();

        services.AddChangeEvents(configuration).AddChangeEvents(configuration);
        using var provider = services.BuildServiceProvider();

        provider.GetRequiredService<TimeProvider>().ShouldBeSameAs(timeProvider);
        services.Count(descriptor => descriptor.ServiceType == typeof(ChangeEventMapper)).ShouldBe(1);
    }

    private static ServiceProvider Build(Dictionary<string, string?> settings)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        return new ServiceCollection().AddChangeEvents(configuration).BuildServiceProvider();
    }

    private sealed class FixedTimeProvider : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 12, 6, 0, 0, 0, TimeSpan.Zero);
    }
}
