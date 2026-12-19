using _42.Testing.UI.Automation.Runtime.Reporting;
using _42.Testing.UI.Automation.Runtime.Settings;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace _42.Testing.UI.Automation.Runtime.Recording;

// The publishers of a recording run (Recording:Publish): every test management provider that keeps recordings
// (ITestRecordingPublisherProvider) and whose Reporting:<System> section is configured, whether or not the run is
// reported or the provider reports runs. A provider that refuses its section stops the session: a run asked to publish
// must not record for nothing.
public static class RecordingPublisherFactory
{
    public static IReadOnlyList<ITestRecordingPublisher> Create(UiAutomationSettings settings, IReadOnlyList<ITestManagementProvider> providers, IServiceProvider services, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(providers);
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(logger);

        var reporterServices = ReporterServices.For(services, settings.Configuration, logger);
        var publishers = new List<ITestRecordingPublisher>();
        foreach (var provider in providers.OfType<ITestRecordingPublisherProvider>())
        {
            var section = settings.Configuration.GetSection($"Reporting:{provider.System}");
            if (section.Exists())
            {
                publishers.Add(provider.CreateRecordingPublisher(reporterServices, section));
            }
        }

        if (publishers.Count == 0)
        {
            throw new UiAutomationSettingsException(["Recording:Publish needs a system that keeps recordings: configure Reporting:<System> (e.g. Reporting:Testiny with its ProjectId and ApiKey) of a test management provider that publishes recordings."], settings.Sources);
        }

        return publishers;
    }
}
