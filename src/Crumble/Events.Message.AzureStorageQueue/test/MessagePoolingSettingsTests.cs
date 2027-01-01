using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Shouldly;
using Xunit;

namespace _42.Crumble.Events.Message.AzureStorageQueue.UnitTests;

/// <summary>Which settings are refused at the start, and that the ones without a change are not.</summary>
public class MessagePoolingSettingsTests
{
    [Fact]
    public void The_default_settings_are_valid()
    {
        var settings = ReadSettings(null);

        settings.PoolingMaxInterval.ShouldBe(TimeSpan.FromMinutes(1));
        settings.BatchSize.ShouldBe(Math.Min(Environment.ProcessorCount, 32));
    }

    [Theory]
    [InlineData(nameof(MessagePoolingSettings.PoolingMinInterval), 0)]
    [InlineData(nameof(MessagePoolingSettings.PoolingMaxInterval), 0.01)]
    [InlineData(nameof(MessagePoolingSettings.PoolingMaxInterval), 86401)]
    [InlineData(nameof(MessagePoolingSettings.BatchSize), 0)]
    [InlineData(nameof(MessagePoolingSettings.BatchSize), 33)]
    [InlineData(nameof(MessagePoolingSettings.VisibilityTimeout), 0.5)]
    [InlineData(nameof(MessagePoolingSettings.VisibilityTimeout), 604801)]
    [InlineData(nameof(MessagePoolingSettings.MaxDequeueCount), 0)]
    public void Settings_that_cannot_work_are_refused(string setting, double value)
    {
        var property = typeof(MessagePoolingSettings).GetProperty(setting)!;
        object typed = property.PropertyType == typeof(int) ? (int)value : TimeSpan.FromSeconds(value);

        Should.Throw<OptionsValidationException>(() => ReadSettings(settings => property.SetValue(settings, typed)))
            .Failures.ShouldHaveSingleItem().ShouldStartWith(setting);
    }

    [Theory]
    [InlineData(1, 1, 1, 1)]
    [InlineData(32, 604800, 1, 86400)]
    public void Settings_at_their_limits_are_valid(int batchSize, int visibilitySeconds, int minSeconds, int maxSeconds)
    {
        Should.NotThrow(() => ReadSettings(settings =>
        {
            settings.BatchSize = batchSize;
            settings.VisibilityTimeout = TimeSpan.FromSeconds(visibilitySeconds);
            settings.PoolingMinInterval = TimeSpan.FromSeconds(minSeconds);
            settings.PoolingMaxInterval = TimeSpan.FromSeconds(maxSeconds);
            settings.MaxDequeueCount = 1;
        }));
    }

    private static MessagePoolingSettings ReadSettings(Action<MessagePoolingSettings>? configure)
    {
        using var provider = new ServiceCollection().AddMessagePolling(configure).BuildServiceProvider();
        return provider.GetRequiredService<IOptions<MessagePoolingSettings>>().Value;
    }
}
