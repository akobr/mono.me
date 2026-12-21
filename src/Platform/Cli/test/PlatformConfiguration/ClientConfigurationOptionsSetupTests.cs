using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions;
using _42.Platform.Cli.Configuration;
using _42.Platform.Cli.PlatformConfiguration;
using _42.Platform.Storyteller.Clients;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Shouldly;
using Xunit;

namespace _42.Platform.Cli.UnitTests.PlatformConfiguration;

// The order of the telemetry settings, for each one on its own: built-in < the platform < the local configuration.
public class ClientConfigurationOptionsSetupTests
{
    private const string LocalDsn = "https://local@o1.ingest.de.sentry.io/1";
    private const string PlatformDsn = "https://platform@o1.ingest.de.sentry.io/2";

    private static readonly ClientConfiguration FromPlatform = new()
    {
        SentryDsn = PlatformDsn,
        PostHogProjectToken = "phc_platform",
        PostHogHost = "https://platform.example.test",
    };

    // What an installed sform sends today, as long as nobody sets anything.
    [Fact]
    public void WithoutAnySource_TheBuiltInValuesApply()
    {
        var (logging, telemetry, _) = Resolve(new ClientConfiguration());

        logging.SentryDsn.ShouldBe(ClientConfigurationDefaults.Values.SentryDsn);
        telemetry.PostHogProjectToken.ShouldBe(ClientConfigurationDefaults.Values.PostHogProjectToken);
        telemetry.PostHogHost.ShouldBe("https://eu.i.posthog.com");
    }

    [Fact]
    public void ThePlatform_WinsOverTheBuiltInValues()
    {
        var (logging, telemetry, _) = Resolve(FromPlatform);

        logging.SentryDsn.ShouldBe(PlatformDsn);
        telemetry.PostHogProjectToken.ShouldBe("phc_platform");
        telemetry.PostHogHost.ShouldBe("https://platform.example.test");
    }

    [Fact]
    public void AnEmptyValueOfThePlatform_TurnsTheFeatureOff()
    {
        var (logging, telemetry, _) = Resolve(new ClientConfiguration { SentryDsn = string.Empty, PostHogProjectToken = string.Empty });

        logging.SentryDsn.ShouldBeEmpty();
        telemetry.PostHogProjectToken.ShouldBeEmpty();
    }

    [Fact]
    public void ALocalValue_WinsOverThePlatform_AndLeavesTheOthersToIt()
    {
        var (logging, telemetry, _) = Resolve(FromPlatform, ("logging:sentryDsn", LocalDsn), ("telemetry:postHogProjectToken", string.Empty));

        logging.SentryDsn.ShouldBe(LocalDsn);
        telemetry.PostHogProjectToken.ShouldBeEmpty();
        telemetry.PostHogHost.ShouldBe("https://platform.example.test");
    }

    [Fact]
    public void WithEveryValueLocal_ThePlatformIsNotAsked()
    {
        var (_, _, platform) = Resolve(
            FromPlatform,
            ("logging:sentryDsn", LocalDsn),
            ("telemetry:postHogProjectToken", "phc_local"),
            ("telemetry:postHogHost", "https://local.example.test"));

        platform.Reads.ShouldBe(0);
    }

    // The app.config.json that ships has none of the three: a value there would always win over the platform.
    [Fact]
    public void TheAppConfigThatShips_LeavesTheSettingsToThePlatform()
    {
        var home = Path.Combine(Path.GetTempPath(), "sform-home-" + Guid.NewGuid().ToString("N"));
        var builder = new ConfigurationBuilder().SetBasePath(AppContext.BaseDirectory);
        Startup.AddConfigurationFiles(builder, CliPaths.Create(new FileSystem(), home, AppContext.BaseDirectory, () => throw new InvalidOperationException("The user profile was read.")));
        var configuration = builder.Build();

        configuration["logging:logFilePath"].ShouldNotBeNull();
        configuration["logging:sentryDsn"].ShouldBeNull();
        configuration["telemetry:postHogProjectToken"].ShouldBeNull();
        configuration["telemetry:postHogHost"].ShouldBeNull();
    }

    private static (LoggingOptions Logging, TelemetryOptions Telemetry, FakePlatform Platform) Resolve(ClientConfiguration platform, params (string Key, string Value)[] local)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(Array.ConvertAll(local, setting => new KeyValuePair<string, string?>(setting.Key, setting.Value)))
            .Build();
        var fake = new FakePlatform(platform);
        var services = new ServiceCollection();
        services.Configure<LoggingOptions>(configuration.GetSection(ConfigurationSections.LOGGING));
        services.Configure<TelemetryOptions>(configuration.GetSection(ConfigurationSections.TELEMETRY));
        Startup.ConfigurePlatformConfiguration(services);
        services.AddSingleton<IClientConfigurationProvider>(fake);
        using var provider = services.BuildServiceProvider();

        return (provider.GetRequiredService<IOptions<LoggingOptions>>().Value, provider.GetRequiredService<IOptions<TelemetryOptions>>().Value, fake);
    }

    private sealed class FakePlatform(ClientConfiguration settings) : IClientConfigurationProvider
    {
        public int Reads { get; private set; }

        public ClientConfiguration Get()
        {
            Reads++;
            return settings;
        }
    }
}
