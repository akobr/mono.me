using _42.Testing.UI.Automation.Runtime.Reporting;
using _42.Testing.UI.Automation.Runtime.Settings;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace _42.Testing.UI.Automation.Runtime.Recording.Review;

// The reviewer of a recording run (Recording:Review:Enabled): the provider named by Recording:Review:Reviewer, or the
// first whose section Recording:Review:<Name> exists. Without one, or when it refuses its section (e.g. no API key), the
// reviews have the checks only, and Reason says why; it never stops the run.
public static class RecordingReviewerFactory
{
    public static RecordingReviewerChoice Create(UiAutomationSettings settings, IReadOnlyList<IRecordingReviewerProvider> providers, IServiceProvider services, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(providers);
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(logger);

        var named = settings.Recording.Review.Reviewer;
        var candidates = providers
            .Where(provider => named is null || string.Equals(provider.Name, named, StringComparison.OrdinalIgnoreCase))
            .Select(provider => (Provider: provider, Section: settings.Configuration.GetSection($"Recording:Review:{provider.Name}")))
            .Where(candidate => candidate.Section.Exists())
            .ToList();

        if (candidates.Count == 0)
        {
            var reason = providers.Count == 0
                ? "No reviewer: the setup lists no reviewer of recordings (IUiAutomationSetup.RecordingReviewerProviders)."
                : $"No reviewer: configure Recording:Review:{named ?? providers[0].Name} (e.g. its ApiKey in the user secrets).";
            logger.LogWarning("The QA reviews of the recordings have the checks only. {Reason}", reason);
            return new RecordingReviewerChoice(null, reason);
        }

        var (chosen, section) = candidates[0];
        try
        {
            var reviewer = chosen.CreateReviewer(new ReporterServices(services, settings.Configuration, logger), section);
            logger.LogInformation("The recordings are reviewed by {Reviewer} ({Model}).", reviewer.Name, reviewer.Model);
            return new RecordingReviewerChoice(reviewer, null);
        }
        catch (Exception exception)
        {
            var reason = $"No reviewer: {exception.Message}";
            logger.LogWarning("The QA reviews of the recordings have the checks only. {Reason}", reason);
            return new RecordingReviewerChoice(null, reason);
        }
    }
}
