using Azure.Storage.Blobs;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Moq;
using Orleans;
using Orleans.Hosting;
using Orleans.Runtime;
using Shouldly;
using Xunit;

namespace _42.Crumble.Events.Volume.AzureStorageBlobs.Orleans.UnitTests;

public class EntryPointTests
{
    private readonly Dictionary<string, Mock<IVolumeEventPoolingGrain>> _grains = [];

    [Fact]
    public void A_silo_gets_the_start_of_the_polling_once()
    {
        using var services = CreateServices().AddBlobVolumeEvents().BuildServiceProvider();

        services.GetServices<ILifecycleParticipant<ISiloLifecycle>>().ShouldHaveSingleItem().ShouldBeOfType<VolumeEventsBootstrap>();
        services.GetServices<IValidateOptions<VolumePoolingSettings>>().ShouldHaveSingleItem();
    }

    [Fact]
    public async Task Each_volume_of_a_crumb_is_polled_and_the_one_without_a_name_is_the_default()
    {
        using var services = CreateServices(("one", "invoices", "*.pdf"), ("two", "invoices", null), ("three", null, null), ("four", "$web", null)).BuildServiceProvider();

        await StartAsync(services);

        _grains.Keys.ShouldBe(["VolumePooling:invoices", "VolumePooling:default", "VolumePooling:$web"], ignoreOrder: true);
        _grains.Values.ShouldAllBe(static grain => grain.Invocations.Count(static call => call.Method.Name == "StartPooling") == 1);
    }

    /// <summary>The start waits for the end of a page, which takes too long when the storage hangs.</summary>
    [Fact]
    public async Task A_volume_that_is_polled_is_not_started_again()
    {
        using var services = CreateServices(("one", "invoices", null)).BuildServiceProvider();
        GetGrain("VolumePooling:invoices").Setup(static it => it.IsPooling()).ReturnsAsync(true);

        await StartAsync(services);

        _grains["VolumePooling:invoices"].Verify(static it => it.StartPooling(), Times.Never);
    }

    [Theory]
    [InlineData("My-Volume")]
    [InlineData("my_volume")]
    [InlineData("a--b")]
    [InlineData("-ab")]
    [InlineData("ab-")]
    [InlineData("ab")]
    [InlineData("")]
    [InlineData("abc\n")]
    [InlineData("a234567890123456789012345678901234567890123456789012345678901234")]
    public async Task A_name_that_no_container_can_have_stops_the_start_of_the_silo(string volume)
    {
        using var services = CreateServices(("one", "invoices", null), ("Tests.Crumb", volume, null)).BuildServiceProvider();

        var failure = await Should.ThrowAsync<InvalidOperationException>(StartAsync(services));

        failure.Message.ShouldStartWith($"The crumb 'Tests.Crumb' listens to the volume '{volume}'");
        _grains.ShouldBeEmpty();
    }

    /// <summary>A misspelled key would otherwise be a container that does not exist, with a warning at each tick.</summary>
    [Fact]
    public async Task A_volume_that_is_not_named_stops_the_start_of_a_silo_that_names_others()
    {
        var collection = CreateServices(("one", "invoices", null), ("Tests.Crumb", "invoice", null));
        collection.AddVolumeMap().Configure(static map =>
        {
            map.StoreOfAll = null;
            map.Add(new VolumeRegistration("invoices", BlobStorage.StoreName));
        });
        using var services = collection.BuildServiceProvider();

        var failure = await Should.ThrowAsync<InvalidOperationException>(StartAsync(services));

        failure.Message.ShouldStartWith("The crumb 'Tests.Crumb' listens to the volume 'invoice', which has no store.");
        _grains.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_volume_in_a_store_without_its_events_stops_the_start_of_the_silo()
    {
        var collection = CreateServices(("one", "invoices", null), ("Tests.Crumb", "scans", null));
        collection.AddVolumeMap().Configure(static map =>
        {
            map.StoreOfAll = null;
            map.Add(new VolumeRegistration("invoices", BlobStorage.StoreName));
            map.Add(new VolumeRegistration("scans", "other store"));
        });
        using var services = collection.BuildServiceProvider();

        var failure = await Should.ThrowAsync<InvalidOperationException>(StartAsync(services));

        failure.Message.ShouldStartWith("The crumb 'Tests.Crumb' listens to the volume 'scans' in the store 'other store', whose events are not turned on");
        _grains.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_filter_that_matches_nothing_stops_the_start_of_the_silo()
    {
        using var services = CreateServices(("Tests.Crumb", "invoices", "in//*.pdf")).BuildServiceProvider();

        var failure = await Should.ThrowAsync<InvalidOperationException>(StartAsync(services));

        failure.Message.ShouldStartWith("The volume event of the crumb 'Tests.Crumb' cannot be used. The path filter 'in//*.pdf'");
        _grains.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_silo_without_a_client_does_not_start_when_a_crumb_has_a_volume()
    {
        using var services = CreateServices(("one", "invoices", null)).RemoveClient().BuildServiceProvider();

        (await Should.ThrowAsync<InvalidOperationException>(StartAsync(services))).Message.ShouldContain(nameof(BlobServiceClient));
    }

    [Fact]
    public async Task A_silo_without_a_volume_needs_no_client()
    {
        using var services = CreateServices().RemoveClient().BuildServiceProvider();

        await StartAsync(services);

        _grains.ShouldBeEmpty();
    }

    /// <summary>A polling that cannot start, for example without a storage of the grains, would otherwise go unnoticed.</summary>
    [Fact]
    public async Task A_polling_that_cannot_start_stops_the_start_of_the_silo()
    {
        using var services = CreateServices(("one", "invoices", null)).BuildServiceProvider();
        var failure = new InvalidOperationException("storage");
        GetGrain("VolumePooling:invoices").Setup(static it => it.StartPooling()).ThrowsAsync(failure);

        (await Should.ThrowAsync<InvalidOperationException>(StartAsync(services))).ShouldBeSameAs(failure);
    }

    [Fact]
    public void The_default_settings_are_valid()
    {
        using var services = CreateServices().BuildServiceProvider();

        Should.NotThrow(() => services.GetRequiredService<IStartupValidator>().Validate());
        var settings = services.GetRequiredService<IOptionsMonitor<VolumePoolingSettings>>().Get(BlobStorage.StoreName);
        (settings.PoolingInterval, settings.SettlingTime, settings.PageSize, settings.IsTurnedOn)
            .ShouldBe((TimeSpan.FromMinutes(10), TimeSpan.FromSeconds(30), 5_000, true));
    }

    [Theory]
    [InlineData(59, 0, nameof(VolumePoolingSettings.PoolingInterval))]
    [InlineData(0, 0, nameof(VolumePoolingSettings.PoolingInterval))]
    [InlineData(-60, 0, nameof(VolumePoolingSettings.PoolingInterval))]
    [InlineData(900_000_000_000, 0, nameof(VolumePoolingSettings.PoolingInterval))]
    [InlineData(60, -1, nameof(VolumePoolingSettings.SettlingTime))]
    [InlineData(60, 900_000_000_000, nameof(VolumePoolingSettings.SettlingTime))]
    public void A_wrong_setting_stops_the_start_of_the_silo(long interval, long settling, string setting)
    {
        using var services = CreateServices()
            .AddBlobVolumeEvents(settings =>
            {
                settings.PoolingInterval = TimeSpan.FromSeconds(interval);
                settings.SettlingTime = TimeSpan.FromSeconds(settling);
            })
            .BuildServiceProvider();

        Should.Throw<OptionsValidationException>(() => services.GetRequiredService<IStartupValidator>().Validate())
            .Message.ShouldContain($"VolumePoolingSettings.{setting}");
    }

    [Fact]
    public void The_shortest_interval_is_the_one_of_the_reminders()
    {
        using var services = CreateServices()
            .Configure<ReminderOptions>(static options => options.MinimumReminderPeriod = TimeSpan.FromSeconds(5))
            .AddBlobVolumeEvents(static settings => settings.PoolingInterval = TimeSpan.FromSeconds(5))
            .BuildServiceProvider();

        Should.NotThrow(() => services.GetRequiredService<IStartupValidator>().Validate());
    }

    private static async Task StartAsync(IServiceProvider services)
    {
        var lifecycle = new Mock<ISiloLifecycle>();
        ILifecycleObserver? observer = null;
        lifecycle
            .Setup(static it => it.Subscribe(It.IsAny<string>(), ServiceLifecycleStage.Active, It.IsAny<ILifecycleObserver>()))
            .Callback((string _, int _, ILifecycleObserver subscribed) => observer = subscribed);

        services.GetServices<ILifecycleParticipant<ISiloLifecycle>>().ShouldHaveSingleItem().Participate(lifecycle.Object);

        await observer.ShouldNotBeNull().OnStart(TestContext.Current.CancellationToken);
    }

    private Mock<IVolumeEventPoolingGrain> GetGrain(string key)
    {
        if (!_grains.TryGetValue(key, out var grain))
        {
            _grains[key] = grain = new Mock<IVolumeEventPoolingGrain>();
        }

        return grain;
    }

    private Services CreateServices(params (string Crumb, string? Volume, string? Filter)[] events)
    {
        var models = events
            .Select(static declared => new EventModel<VolumeEventAttribute, string>
            {
                CrumbKey = declared.Crumb,
                Event = new VolumeEventAttribute { VolumeKey = declared.Volume, PathFilter = declared.Filter },
                Executor = static (_, _) => Task.CompletedTask,
            })
            .ToArray();
        var factory = new Mock<IGrainFactory>();
        factory
            .Setup(static it => it.GetGrain<IVolumeEventPoolingGrain>(It.IsAny<string>(), null))
            .Returns((string key, string? _) => GetGrain(key).Object);

        var services = new Services();
        services
            .AddSingleton(factory.Object)
            .AddSingleton(Mock.Of<BlobServiceClient>())
            .AddSingleton(Mock.Of<IEventRegistry>(registry => registry.GetEvents<VolumeEventAttribute, string>() == models))
            .AddBlobVolumes()
            .AddBlobVolumeEvents();
        return services;
    }

    private sealed class Services : ServiceCollection
    {
        public Services RemoveClient()
        {
            Remove(this.Single(static service => service.ServiceType == typeof(BlobServiceClient)));
            return this;
        }
    }
}
