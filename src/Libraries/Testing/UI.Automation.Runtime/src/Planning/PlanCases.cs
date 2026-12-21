using _42.Testing.UI.Automation.Runtime.Reporting;
using _42.Testing.UI.Automation.Runtime.Settings;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace _42.Testing.UI.Automation.Runtime.Planning;

// The case ids of a test by system, for its plan: a test links a case by one id, and each system has its own form of it.
// For each link, in this order:
// 1. every registered provider the link applies to gives its form: one whose cases are not at hand (e.g. Testiny) by
//    NormalizeCaseId, which needs no settings; one whose cases are files at hand (ReadsLocalCases, e.g. repository
//    mode) by FindCaseId of its step source, only while its section Reporting:<System> exists (491 gives SCH-TYP-06),
//    because without it nobody knows the case files, and its NormalizeCaseId would take 491 as an id of its own;
// 2. a link no provider took goes to the first provider it applies to whose NormalizeCaseId takes it, so SCH-TYP-06 is
//    an id of Repository without the section too;
// 3. a link still left keeps its id as written, under its own System, or under Unknown, so a misspelled id shows.
// An id is in a list once. No external system is asked, so a plan works offline and depends only on the commit and the
// settings. The step source of a local provider is made once, with the setup's services, the run's configuration, no
// recording store and a silent logger (a session that reads the cases logs their problems); one that throws is one
// warning, "The plan has no ids of <System>: <message>", and its provider then counts as one without its section.
public sealed class PlanCases
{
    // The system of a link that no provider reads and that names no system itself.
    public const string UnknownSystem = "Unknown";

    private readonly UiAutomationSettings settings;
    private readonly IReadOnlyList<ITestManagementProvider> providers;
    private readonly IServiceProvider services;
    private readonly ILogger logger;
    private readonly Dictionary<ITestManagementProvider, ILocalTestCaseStepSource?> localSources = [];

    public PlanCases(UiAutomationSettings settings, AutomationSessionOptions options)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(options);

        this.settings = settings;
        providers = options.TestManagementProviders.DistinctBy(provider => provider.System, StringComparer.OrdinalIgnoreCase).ToArray();
        services = new ReporterServices(options.Services ?? EmptyServiceProvider.Instance, settings.Configuration, NullLogger.Instance);
        logger = options.Logger ?? NullLogger.Instance;
    }

    public IReadOnlyDictionary<string, IReadOnlyList<string>> Of(IReadOnlyList<TestCaseLink> links)
    {
        ArgumentNullException.ThrowIfNull(links);

        var cases = new SortedDictionary<string, SortedSet<string>>(StringComparer.Ordinal);
        foreach (var link in links)
        {
            ArgumentNullException.ThrowIfNull(link);

            var applying = providers.Where(provider => link.AppliesTo(provider.System)).ToArray();
            var taken = false;
            foreach (var provider in applying)
            {
                if (FormOf(provider, link.Id) is { } id)
                {
                    Add(cases, provider.System, id);
                    taken = true;
                }
            }

            if (!taken && applying.FirstOrDefault(provider => provider.NormalizeCaseId(link.Id) is not null) is { } first)
            {
                Add(cases, first.System, first.NormalizeCaseId(link.Id)!);
                taken = true;
            }

            if (!taken)
            {
                Add(cases, SystemOf(link), link.Id);
            }
        }

        return cases.ToDictionary(pair => pair.Key, pair => (IReadOnlyList<string>)[.. pair.Value], StringComparer.Ordinal);
    }

    private static void Add(SortedDictionary<string, SortedSet<string>> cases, string system, string id)
    {
        if (!cases.TryGetValue(system, out var ids))
        {
            cases[system] = ids = new SortedSet<string>(StringComparer.Ordinal);
        }

        ids.Add(id);
    }

    // The provider's form of the id by rule 1; null when it does not take it or is not asked.
    private string? FormOf(ITestManagementProvider provider, string id)
    {
        if (provider is not ITestCaseStepSourceProvider { ReadsLocalCases: true } local)
        {
            return provider.NormalizeCaseId(id);
        }

        if (LocalSourceOf(local) is not { } source)
        {
            return null;
        }

        try
        {
            return source.FindCaseId(id);
        }
        catch (Exception exception)
        {
            NoIdsOf(provider, exception);
            return null;
        }
    }

    // The step source of a local provider whose section exists, made at its first use; null without the section or after
    // it threw.
    private ILocalTestCaseStepSource? LocalSourceOf(ITestCaseStepSourceProvider provider)
    {
        if (localSources.TryGetValue(provider, out var known))
        {
            return known;
        }

        localSources[provider] = null;
        var section = settings.Configuration.GetSection($"Reporting:{provider.System}");
        if (!section.Exists())
        {
            return null;
        }

        try
        {
            return localSources[provider] = provider.CreateStepSource(services, section) as ILocalTestCaseStepSource;
        }
        catch (Exception exception)
        {
            NoIdsOf(provider, exception);
            return null;
        }
    }

    // The one warning of a local provider whose cases cannot be read; it then counts as one without its section.
    private void NoIdsOf(ITestManagementProvider provider, Exception exception)
    {
        logger.LogWarning("The plan has no ids of {System}: {Message}", provider.System, exception.Message);
        localSources[provider] = null;
    }

    // The link's own system, as a registered provider names it; Unknown without one.
    private string SystemOf(TestCaseLink link)
    {
        if (string.IsNullOrWhiteSpace(link.System))
        {
            return UnknownSystem;
        }

        return providers.FirstOrDefault(provider => string.Equals(provider.System, link.System, StringComparison.OrdinalIgnoreCase))?.System ?? link.System;
    }
}
