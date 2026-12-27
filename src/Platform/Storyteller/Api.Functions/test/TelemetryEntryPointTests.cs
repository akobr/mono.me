using System.Text.Json;
using _42.Platform.Storyteller.Api.ErrorReporting;
using _42.Platform.Storyteller.Api.Telemetry;
using Microsoft.ApplicationInsights.Channel;
using Microsoft.ApplicationInsights.DataContracts;
using Microsoft.ApplicationInsights.Extensibility;
using Microsoft.ApplicationInsights.WindowsServer.TelemetryChannel;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Sentry.Extensions.Logging;

namespace _42.Platform.Storyteller.Api.Functions.UnitTests;

// What reaches Application Insights: the worker's levels, their overrides and its sampling, on the registration of
// Program.cs with a recording channel, and the levels and the sampling of the host in host.json.
public class TelemetryEntryPointTests
{
    private const string PlatformCategory = "_42.Platform.Storyteller.Api.V1.ConfigurationsHttp";

    [Theory]
    [InlineData("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Information, false)]
    [InlineData("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Warning, true)]
    [InlineData("Microsoft.AspNetCore.Routing.EndpointMiddleware", LogLevel.Information, false)]
    [InlineData("Azure.Core", LogLevel.Information, false)]
    [InlineData("Azure.Core", LogLevel.Error, true)]
    [InlineData("Azure.Identity", LogLevel.Information, false)]
    [InlineData("System.Net.Http.HttpClient.federation-metadata.ClientHandler", LogLevel.Information, false)]
    [InlineData("A.Library.Of.Tomorrow", LogLevel.Information, false)]
    [InlineData("A.Library.Of.Tomorrow", LogLevel.Warning, true)]
    [InlineData(PlatformCategory, LogLevel.Information, true)]
    [InlineData(PlatformCategory, LogLevel.Error, true)]
    [InlineData(PlatformCategory, LogLevel.Debug, false)]
    public async Task AddTelemetry_WithoutSettings_SendsWarningsAndThePlatformsInformation(string category, LogLevel level, bool isSent)
    {
        (await IsSentAsync(category, level)).ShouldBe(isSent);
    }

    [Theory]
    [InlineData("Logging:LogLevel:Microsoft:AspNetCore", "Information", "Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Information, true)]
    [InlineData("Logging:LogLevel:Microsoft.AspNetCore", "Information", "Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Information, true)]
    [InlineData("Logging:LogLevel:Microsoft:AspNetCore", "Information", "Azure.Core", LogLevel.Information, false)]
    [InlineData("Logging:LogLevel:Default", "Information", "Azure.Core", LogLevel.Information, true)]
    [InlineData("Logging:LogLevel:default", " error ", "Azure.Core", LogLevel.Warning, false)]
    [InlineData("Logging:LogLevel:Default", "Error", PlatformCategory, LogLevel.Information, true)]
    [InlineData("Logging:LogLevel:_42", "Debug", PlatformCategory, LogLevel.Debug, true)]
    [InlineData("Logging:LogLevel:_42", "Warning", PlatformCategory, LogLevel.Information, false)]
    [InlineData("Logging:LogLevel:_42:Platform:Storyteller:Api", "None", PlatformCategory, LogLevel.Critical, false)]
    [InlineData("Logging:ApplicationInsights:LogLevel:Default", "None", PlatformCategory, LogLevel.Information, true)]
    public async Task AddTelemetry_ALogLevelSetting_OverridesTheCode(string key, string value, string category, LogLevel level, bool isSent)
    {
        (await IsSentAsync(category, level, (key, value))).ShouldBe(isSent);
    }

    [Theory]
    [InlineData("Warn")]
    [InlineData("42")]
    [InlineData("2")]
    [InlineData("Debug,Information")]
    public async Task AddTelemetry_AnInvalidLevel_IsIgnoredWithAWarning(string value)
    {
        var channel = new RecordingChannel();
        await using var provider = BuildProvider(channel, ("Logging:LogLevel:Default", value));

        await StartWarningsAsync(provider);
        provider.GetRequiredService<ILoggerFactory>().CreateLogger("Azure.Core").LogInformation("information");

        var trace = channel.Items.OfType<TraceTelemetry>().ShouldHaveSingleItem();
        trace.Message.ShouldBe("The value of Logging:LogLevel:Default is not valid; it is ignored.");
        trace.SeverityLevel.ShouldBe(SeverityLevel.Warning);
    }

    [Fact]
    public void ReadLogLevels_AnEmptyValue_IsNoOverride()
    {
        var (levels, invalid) = TelemetryEntryPoint.ReadLogLevels(
            Configuration(("Logging:LogLevel:Default", " ")).GetSection(TelemetryEntryPoint.LogLevelSection));

        levels.ShouldBeEmpty();
        invalid.ShouldBeEmpty();
    }

    // User secrets as JSON have the category with periods, local.settings.json the nested one; the sources don't decide.
    [Theory]
    [InlineData("Logging:LogLevel:Microsoft.AspNetCore", "Logging:LogLevel:Microsoft:AspNetCore")]
    [InlineData("Logging:LogLevel:Microsoft:AspNetCore", "Logging:LogLevel:Microsoft.AspNetCore")]
    public void ReadLogLevels_ACategoryInBothSpellings_TheNestedOneWins(string lowerSource, string higherSource)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection([KeyValuePair.Create(lowerSource, LevelOf(lowerSource))])
            .AddInMemoryCollection([KeyValuePair.Create(higherSource, LevelOf(higherSource))])
            .Build();

        var (levels, _) = TelemetryEntryPoint.ReadLogLevels(configuration.GetSection(TelemetryEntryPoint.LogLevelSection));

        levels[^1].ShouldBe(KeyValuePair.Create<string?, LogLevel>("Microsoft.AspNetCore", LogLevel.Information));

        static string? LevelOf(string key) => key.Contains('.') ? "Error" : "Information";
    }

    // Error reporting documents that Logging:Sentry is ignored, and Sentry's own filter decides what it gets.
    [Fact]
    public async Task AddTelemetry_WithErrorReporting_LeavesSentryAlone()
    {
        var configuration = Configuration(
            ("Sentry:Dsn", ErrorReportingHarness.Dsn),
            ("Logging:Sentry:Debug", "true"),
            ("Logging:Sentry:LogLevel:Default", "None"));
        var services = new ServiceCollection();
        services.AddTelemetry(configuration);
        services.AddErrorReporting(configuration, new TestHostEnvironment("Production"));
        await using var provider = services.BuildServiceProvider();

        provider.GetRequiredService<IOptions<SentryLoggingOptions>>().Value.Debug.ShouldBeFalse();
        provider.GetRequiredService<IOptions<LoggerFilterOptions>>().Value.Rules
            .ShouldNotContain(rule => rule.ProviderName == "Sentry" || rule.LogLevel == LogLevel.None && rule.CategoryName == null);
    }

    [Fact]
    public async Task AddTelemetry_TheSampling_HasABudgetForDependenciesAndOneForTheRest()
    {
        await using var provider = BuildProvider(new RecordingChannel());

        var processors = provider.GetRequiredService<TelemetryConfiguration>().DefaultTelemetrySink.TelemetryProcessors;
        var samplers = processors.OfType<AdaptiveSamplingTelemetryProcessor>().ToList();

        samplers.Count.ShouldBe(2);
        samplers[0].IncludedTypes.ShouldBe("Dependency");
        samplers[0].MaxTelemetryItemsPerSecond.ShouldBe(1);
        samplers[0].SamplingPercentageDecreaseTimeout.ShouldBe(TimeSpan.FromSeconds(30));
        samplers[0].SamplingPercentageIncreaseTimeout.ShouldBe(TimeSpan.FromMinutes(1));
        samplers[1].ExcludedTypes.ShouldBe("Dependency");
        samplers[1].IncludedTypes.ShouldBeNullOrEmpty();
        samplers[1].MaxTelemetryItemsPerSecond.ShouldBe(5);

        // The standard metrics are taken from the items before they are sampled.
        processors.Select(processor => processor.GetType().Name).ToList()
            .IndexOf("AutocollectedMetricsExtractor")
            .ShouldBeInRange(0, processors.IndexOf(samplers[0]) - 1);
    }

    [Theory]
    [InlineData("false", 0, false)]
    [InlineData("true", 2, false)]
    [InlineData(" ", 2, false)]
    [InlineData("no", 2, true)]
    [InlineData("0", 2, true)]
    public async Task AddTelemetry_TheSwitchOfTheSdk_TurnsTheSamplingOff(string value, int samplers, bool isWarned)
    {
        var channel = new RecordingChannel();
        await using var provider = BuildProvider(channel, ("ApplicationInsights:EnableAdaptiveSampling", value));

        provider.GetRequiredService<TelemetryConfiguration>().DefaultTelemetrySink.TelemetryProcessors
            .OfType<AdaptiveSamplingTelemetryProcessor>()
            .Count()
            .ShouldBe(samplers);

        await StartWarningsAsync(provider);
        channel.Items.OfType<TraceTelemetry>().Select(trace => trace.Message)
            .ShouldBe(isWarned ? ["The value of ApplicationInsights:EnableAdaptiveSampling is not valid; it is ignored."] : []);
    }

    [Fact]
    public void HostJson_LogsWarningsRequestsAndMetrics()
    {
        using var host = ReadHostJson();

        // No "default": it replaces the host's own list of categories and lets new ones in (Azure.Core).
        host.RootElement.GetProperty("logging").GetProperty("logLevel").EnumerateObject()
            .ToDictionary(level => level.Name, level => level.Value.GetString())
            .ShouldBe(
                new Dictionary<string, string?>
                {
                    ["Function"] = "Warning",
                    ["Host"] = "Warning",
                    ["Microsoft"] = "Warning",

                    // What the worker writes to its console: the stack trace of a crash, which nothing else reports.
                    ["Host.Function.Console"] = "Information",
                    ["Host.Results"] = "Information",
                    ["Host.Aggregator"] = "Information",
                },
                ignoreOrder: true);
    }

    [Fact]
    public void HostJson_SamplesEverythingButRequests()
    {
        using var host = ReadHostJson();
        var sampling = host.RootElement.GetProperty("logging").GetProperty("applicationInsights").GetProperty("samplingSettings");

        sampling.GetProperty("isEnabled").GetBoolean().ShouldBeTrue();
        sampling.GetProperty("excludedTypes").GetString().ShouldBe("Request");
    }

    private static JsonDocument ReadHostJson()
    {
        return JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "host.json")));
    }

    private static async Task<bool> IsSentAsync(string category, LogLevel level, params (string Key, string Value)[] settings)
    {
        var channel = new RecordingChannel();
        await using var provider = BuildProvider(channel, settings);

        provider.GetRequiredService<ILoggerFactory>().CreateLogger(category).Log(level, "a message");

        return channel.Items.OfType<TraceTelemetry>().Any(trace => trace.Message == "a message");
    }

    private static async Task StartWarningsAsync(IServiceProvider provider)
    {
        foreach (var service in provider.GetServices<IHostedService>().OfType<TelemetryWarnings>())
        {
            await service.StartAsync(TestContext.Current.CancellationToken);
        }
    }

    // The modules collect in the background (live metrics, performance counters, outgoing calls); the tests need none.
    private static ServiceProvider BuildProvider(RecordingChannel channel, params (string Key, string Value)[] settings)
    {
        var configuration = Configuration(settings);
        var services = new ServiceCollection();
        services.AddSingleton(configuration);
        services.AddTelemetry(configuration);
        services.RemoveAll<ITelemetryModule>();
        services.AddSingleton<ITelemetryChannel>(channel);
        return services.BuildServiceProvider();
    }

    private static IConfiguration Configuration(params (string Key, string Value)[] settings)
    {
        return new ConfigurationBuilder()
            .AddInMemoryCollection(settings.Select(setting => KeyValuePair.Create(setting.Key, (string?)setting.Value)))
            .Build();
    }

    private sealed class RecordingChannel : ITelemetryChannel
    {
        private readonly List<ITelemetry> _items = [];

        public IReadOnlyList<ITelemetry> Items => _items;

        public bool? DeveloperMode { get; set; }

        public string EndpointAddress { get; set; } = "https://telemetry.invalid/";

        public void Send(ITelemetry item)
        {
            _items.Add(item);
        }

        public void Flush()
        {
        }

        public void Dispose()
        {
        }
    }
}
