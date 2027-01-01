using Azure.Storage.Blobs;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Shouldly;
using Xunit;
using static _42.Crumble.Events.Volume.AzureStorageBlobs.UnitTests.TestApplication;

namespace _42.Crumble.Events.Volume.AzureStorageBlobs.UnitTests;

/// <summary>What is wrong in the application stops its start, when one of its crumbs listens to a volume.</summary>
public class PollingSetupTests
{
    [Fact]
    public async Task A_name_that_no_container_can_have_stops_the_start()
    {
        await using var application = new TestApplication(On("documents"), On("My-Volume", crumb: "Tests.Crumb"));

        (await Should.ThrowAsync<InvalidOperationException>(application.StartAsync()))
            .Message.ShouldStartWith("The crumb 'Tests.Crumb' listens to the volume 'My-Volume'");
    }

    [Fact]
    public async Task A_filter_that_matches_nothing_stops_the_start()
    {
        await using var application = new TestApplication(On("documents", "in//*.pdf", "Tests.Crumb"));

        (await Should.ThrowAsync<InvalidOperationException>(application.StartAsync()))
            .Message.ShouldStartWith("The volume event of the crumb 'Tests.Crumb' cannot be used. The path filter 'in//*.pdf'");
    }

    [Fact]
    public async Task An_application_without_a_client_does_not_start()
    {
        await using var application = new TestApplication(On("documents")) { OnRegister = static services => services.RemoveAll<BlobServiceClient>() };

        (await Should.ThrowAsync<InvalidOperationException>(application.StartAsync())).Message.ShouldContain(nameof(BlobServiceClient));
    }

    [Fact]
    public async Task An_application_without_a_volume_needs_no_client()
    {
        await using var application = new TestApplication { OnRegister = static services => services.RemoveAll<BlobServiceClient>() };

        await Should.NotThrowAsync(application.StartAsync());
    }

    [Theory]
    [InlineData(0, 0, nameof(VolumePoolingSettings.PoolingInterval))]
    [InlineData(-60, 0, nameof(VolumePoolingSettings.PoolingInterval))]
    [InlineData(900_000_000_000, 0, nameof(VolumePoolingSettings.PoolingInterval))]
    [InlineData(60, -1, nameof(VolumePoolingSettings.SettlingTime))]
    [InlineData(60, 900_000_000_000, nameof(VolumePoolingSettings.SettlingTime))]
    public async Task A_wrong_setting_stops_the_start(long interval, long settling, string setting)
    {
        await using var application = new TestApplication();
        application.Change(settings =>
        {
            settings.PoolingInterval = TimeSpan.FromSeconds(interval);
            settings.SettlingTime = TimeSpan.FromSeconds(settling);
        });

        (await Should.ThrowAsync<OptionsValidationException>(application.StartAsync())).Message.ShouldContain($"VolumePoolingSettings.{setting}");
    }

    /// <summary>A second call adds only its settings, or each volume would have two pollings.</summary>
    [Fact]
    public void The_polling_is_registered_once()
    {
        var services = new ServiceCollection().AddVolumePolling(null).AddVolumePolling(static settings => settings.PageSize = 5);

        services.ShouldContain(static service => service.ServiceType == typeof(IHostedService), 1);
        services.ShouldContain(static service => service.ServiceType == typeof(IValidateOptions<VolumePoolingSettings>), 1);
        services.ShouldContain(static service => service.ServiceType == typeof(TimeProvider), 1);
    }
}
