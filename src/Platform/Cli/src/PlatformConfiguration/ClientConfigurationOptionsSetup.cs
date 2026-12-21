using System;
using _42.Platform.Cli.Configuration;
using _42.Platform.Storyteller.Clients;
using Microsoft.Extensions.Options;

namespace _42.Platform.Cli.PlatformConfiguration;

// The order of sform's telemetry settings, for each one on its own: the built-in default < the platform < the local
// configuration (app.config.json, user secrets, SFORM_<section>__<key>). Runs after the options are bound, so null is a
// setting that no local source has; an empty one is set, and turns the feature off. The platform is asked only for a
// setting that is missing.
internal sealed class ClientConfigurationOptionsSetup : IPostConfigureOptions<LoggingOptions>, IPostConfigureOptions<TelemetryOptions>
{
    private readonly IClientConfigurationProvider _platform;

    public ClientConfigurationOptionsSetup(IClientConfigurationProvider platform)
    {
        _platform = platform;
    }

    public void PostConfigure(string? name, LoggingOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.SentryDsn ??= Resolve(settings => settings.SentryDsn);
    }

    public void PostConfigure(string? name, TelemetryOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.PostHogProjectToken ??= Resolve(settings => settings.PostHogProjectToken);
        options.PostHogHost ??= Resolve(settings => settings.PostHogHost);
    }

    private string? Resolve(Func<ClientConfiguration, string?> setting)
    {
        return setting(_platform.Get()) ?? setting(ClientConfigurationDefaults.Values);
    }
}
