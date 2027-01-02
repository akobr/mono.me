using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Moq;
using Orleans;
using Orleans.Runtime;
using Shouldly;
using Xunit;

namespace _42.Crumble.Events.Volume.FileSystem.Orleans.UnitTests;

public class EntryPointTests
{
    private static readonly string Scans = Path.GetFullPath("/scans");

    private readonly Dictionary<string, Mock<IFileVolumeEventPoolingGrain>> _grains = [];

    [Fact]
    public void A_silo_gets_the_start_of_the_polling_once()
    {
        using var services = CreateServices().AddFileVolumeEvents().BuildServiceProvider();

        services.GetServices<ILifecycleParticipant<ISiloLifecycle>>().ShouldHaveSingleItem().ShouldBeOfType<VolumeEventsBootstrap>();
        services.GetServices<IVolumePooling>().ShouldHaveSingleItem().ShouldBeOfType<FileVolumePooling>();
    }

    /// <summary>The grain can be on a silo of an older version, which has to know what this one needs.</summary>
    [Fact]
    public async Task Each_volume_is_started_with_the_parts_of_its_filters()
    {
        using var services = CreateServices(("one", "scans", "in/*.pdf"), ("two", "scans", "in/2026/**"), ("three", "scans", "out/a*"), ("four", null, null))
            .AddFileVolume("scans", Scans)
            .AddFileVolume("default", Scans)
            .BuildServiceProvider();

        await StartAsync(services);

        _grains.Keys.ShouldBe(["VolumePooling:scans", "VolumePooling:default"], ignoreOrder: true);
        _grains["VolumePooling:scans"].Verify(static it => it.IsPooling(new[] { "in/", "out/" }), Times.Once);
        _grains["VolumePooling:scans"].Verify(static it => it.StartPooling(new[] { "in/", "out/" }), Times.Once);
        _grains["VolumePooling:default"].Verify(static it => it.StartPooling(new[] { string.Empty }), Times.Once);
    }

    [Fact]
    public async Task A_volume_that_is_polled_is_not_started_again()
    {
        using var services = CreateServices(("one", "scans", null)).AddFileVolume("scans", Scans).BuildServiceProvider();
        GetGrain("VolumePooling:scans").Setup(static it => it.IsPooling(It.IsAny<string[]>())).ReturnsAsync(true);

        await StartAsync(services);

        _grains["VolumePooling:scans"].Verify(static it => it.StartPooling(It.IsAny<string[]>()), Times.Never);
    }

    [Fact]
    public async Task A_volume_without_a_folder_stops_the_start_of_the_silo()
    {
        using var services = CreateServices(("one", "scans", null), ("two", "invoices", null)).AddFileVolume("scans", Scans).BuildServiceProvider();

        var exception = await Should.ThrowAsync<InvalidOperationException>(StartAsync(services));

        exception.Message.ShouldStartWith("The crumb 'two' listens to the volume 'invoices', which has no store.");
        _grains.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_volume_that_is_only_said_to_be_files_stops_the_start_of_the_silo()
    {
        using var services = CreateServices(("one", "scans", null)).Configure<VolumeMap>(static map => map.StoreOfAll = FileStorage.StoreName).BuildServiceProvider();

        var exception = await Should.ThrowAsync<InvalidOperationException>(StartAsync(services));

        exception.Message.ShouldBe("The crumb 'one' listens to the volume 'scans', which has no folder. Register it with AddFileVolume().");
    }

    [Fact]
    public void The_settings_are_the_ones_of_this_store_only()
    {
        using var services = CreateServices()
            .AddFileVolumeEvents(static settings => settings.SettlingTime = TimeSpan.FromSeconds(5))
            .Configure<VolumePoolingSettings>(static settings => settings.PageSize = 1)
            .ConfigureAll<VolumePoolingSettings>(static settings => settings.PoolingInterval = TimeSpan.FromMinutes(2))
            .BuildServiceProvider();

        var settings = services.GetRequiredService<IOptionsMonitor<VolumePoolingSettings>>().Get(FileStorage.StoreName);

        settings.IsTurnedOn.ShouldBeTrue();
        settings.SettlingTime.ShouldBe(TimeSpan.FromSeconds(5));
        settings.PoolingInterval.ShouldBe(TimeSpan.FromMinutes(2));
        settings.PageSize.ShouldBe(new VolumePoolingSettings().PageSize);
    }

    private static async Task StartAsync(IServiceProvider services)
    {
        var lifecycle = new Mock<ISiloLifecycle>();
        ILifecycleObserver? observer = null;
        lifecycle
            .Setup(static it => it.Subscribe(It.IsAny<string>(), ServiceLifecycleStage.Active, It.IsAny<ILifecycleObserver>()))
            .Callback((string _, int _, ILifecycleObserver added) => observer = added)
            .Returns(Mock.Of<IDisposable>());

        services.GetRequiredService<ILifecycleParticipant<ISiloLifecycle>>().Participate(lifecycle.Object);
        await observer.ShouldNotBeNull().OnStart(TestContext.Current.CancellationToken);
    }

    private Mock<IFileVolumeEventPoolingGrain> GetGrain(string key)
    {
        return _grains.TryGetValue(key, out var grain) ? grain : _grains[key] = new Mock<IFileVolumeEventPoolingGrain>();
    }

    private IServiceCollection CreateServices(params (string Crumb, string? Volume, string? Filter)[] events)
    {
        EventModel<VolumeEventAttribute, string>[] models =
        [
            .. events.Select(static it => new EventModel<VolumeEventAttribute, string>
            {
                CrumbKey = it.Crumb,
                Event = new VolumeEventAttribute { VolumeKey = it.Volume, PathFilter = it.Filter },
                Executor = static (_, _) => Task.CompletedTask,
            }),
        ];

        var factory = new Mock<IGrainFactory>();
        factory.Setup(static it => it.GetGrain<IFileVolumeEventPoolingGrain>(It.IsAny<string>(), null)).Returns((string key, string? _) => GetGrain(key).Object);

        return new ServiceCollection()
            .AddLogging()
            .AddSingleton(Mock.Of<IEventRegistry>(registry => registry.GetEvents<VolumeEventAttribute, string>() == models))
            .AddSingleton(factory.Object)
            .AddFileVolumeEvents();
    }
}
