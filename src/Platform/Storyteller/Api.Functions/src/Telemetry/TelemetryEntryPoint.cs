using Microsoft.ApplicationInsights.Extensibility;
using Microsoft.ApplicationInsights.WindowsServer.Channel.Implementation;
using Microsoft.ApplicationInsights.WorkerService;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace _42.Platform.Storyteller.Api.Telemetry;

// What the worker sends to Application Insights: its logs, exceptions and dependencies. The requests and the metrics of
// the functions come from the Functions host, whose levels and sampling are in host.json and don't reach the worker
// (docs/Platform/Storyteller/telemetry.md).
public static class TelemetryEntryPoint
{
    internal const string LogLevelSection = "Logging:LogLevel";

    // Without the period, so the app setting Logging__LogLevel___42 is as specific as this rule and wins.
    internal const string PlatformCategory = "_42";

    internal const string SamplingSwitch = "ApplicationInsights:EnableAdaptiveSampling";

    internal const double MaxDependenciesPerSecond = 1;
    internal const double MaxOtherItemsPerSecond = 5;

    private const string DependencyType = "Dependency";
    private const string ApplicationInsightsProvider = "Microsoft.Extensions.Logging.ApplicationInsights.ApplicationInsightsLoggerProvider";

    public static IServiceCollection AddTelemetry(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddApplicationInsightsTelemetryWorkerService(options => options.EnableAdaptiveSampling = false);
        services.ConfigureFunctionsApplicationInsights();

        // The SDK's own switch keeps its meaning: with ApplicationInsights__EnableAdaptiveSampling=false nothing is sampled.
        // A value that is neither true nor false leaves the sampling on, as in the SDK, but says so.
        var samplingSwitch = configuration[SamplingSwitch];
        var isSwitchValid = bool.TryParse(samplingSwitch, out var isSamplingEnabled);

        if (!isSwitchValid || isSamplingEnabled)
        {
            services.Configure<TelemetryConfiguration>(AddSampling);
        }

        if (!isSwitchValid && !string.IsNullOrWhiteSpace(samplingSwitch))
        {
            services.AddWarnings([SamplingSwitch]);
        }

        services.AddLogLevels(configuration);
        return services;
    }

    // The levels of every logger of the worker, except Sentry's, whose own rule lets everything through.
    internal static IServiceCollection AddLogLevels(this IServiceCollection services, IConfiguration configuration)
    {
        var (overrides, invalid) = ReadLogLevels(configuration.GetSection(LogLevelSection));

        services.Configure<LoggerFilterOptions>(options =>
        {
            // The Application Insights SDK adds a rule for its provider that lets only warnings through. A rule with a
            // provider beats every rule without one, so with it neither the platform's information nor an override arrives.
            foreach (var rule in options.Rules.Where(rule => rule.ProviderName == ApplicationInsightsProvider).ToList())
            {
                options.Rules.Remove(rule);
            }

            // Only the platform's own information: what the libraries log for every request (ASP.NET Core, the Azure SDK,
            // HttpClient) repeats the request and its dependencies, but for the query string, and was most of the volume.
            options.Rules.Add(new LoggerFilterRule(null, null, LogLevel.Warning, null));
            options.Rules.Add(new LoggerFilterRule(null, PlatformCategory, LogLevel.Information, null));

            // Last: of two rules for the same category the later one wins.
            foreach (var (category, level) in overrides)
            {
                options.Rules.Add(new LoggerFilterRule(null, category, level, null));
            }
        });

        if (invalid.Count > 0)
        {
            services.AddWarnings(invalid);
        }

        return services;
    }

    // The levels of the app settings, by category; null is every category (Default). Read here and not by the standard
    // binding of the section Logging, which would also bind Logging:Sentry (error reporting ignores it on purpose) and
    // stops the worker on a misspelled level. Nested keys are joined with a period: Logging__LogLevel__Azure__Core names
    // Azure.Core, as an app setting on Linux may not carry a period. Of a category in both spellings, the nested one comes
    // last and wins.
    internal static (IReadOnlyList<KeyValuePair<string?, LogLevel>> Levels, IReadOnlyList<string> Invalid) ReadLogLevels(IConfigurationSection section)
    {
        var levels = new List<KeyValuePair<string?, LogLevel>>();
        var invalid = new List<string>();

        foreach (var (key, value) in section.AsEnumerable(makePathsRelative: true))
        {
            if (key.Length == 0 || string.IsNullOrWhiteSpace(value))
            {
                continue;
            }

            // One name: Enum.TryParse alone also takes numbers and joins names ("Debug,Information" would be Warning).
            var name = value.Trim();

            if (!Enum.GetNames<LogLevel>().Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                invalid.Add($"{LogLevelSection}:{key}");
                continue;
            }

            var category = key.Replace(':', '.');
            var isDefault = category.Equals("Default", StringComparison.OrdinalIgnoreCase);
            levels.Add(new(isDefault ? null : category, Enum.Parse<LogLevel>(name, ignoreCase: true)));
        }

        return (levels, invalid);
    }

    private static void AddWarnings(this IServiceCollection services, IReadOnlyList<string> settings)
    {
        services.AddSingleton<IHostedService>(provider => new TelemetryWarnings(
            provider.GetRequiredService<ILogger<TelemetryWarnings>>(),
            settings));
    }

    // Two budgets per process instead of the SDK's one for everything: the dependencies of a busy instance would
    // otherwise take what the routine traces left. Registered after the SDK's own configuration, whose chain this extends
    // behind the extractor of the standard metrics, so those stay exact. Without Build() the chain would stay as it was.
    private static void AddSampling(TelemetryConfiguration configuration)
    {
        var dependencies = new SamplingPercentageEstimatorSettings
        {
            MaxTelemetryItemsPerSecond = MaxDependenciesPerSecond,

            // A new process sends everything until the first decrease, and a scale-out starts many of them.
            SamplingPercentageDecreaseTimeout = TimeSpan.FromSeconds(30),

            // The calls of a start alone can exceed the budget. With the default of 15 minutes, a quiet instance would
            // then drop half of its dependencies for most of its life.
            SamplingPercentageIncreaseTimeout = TimeSpan.FromMinutes(1),
        };
        var others = new SamplingPercentageEstimatorSettings { MaxTelemetryItemsPerSecond = MaxOtherItemsPerSecond };

        configuration.DefaultTelemetrySink.TelemetryProcessorChainBuilder
            .UseAdaptiveSampling(dependencies, null, includedTypes: DependencyType)
            .UseAdaptiveSampling(others, null, excludedTypes: DependencyType)
            .Build();
    }
}
