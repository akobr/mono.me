using _42.Testing.UI.Automation.Runtime.Settings;
using _42.Testing.UI.Automation.Runtime.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace _42.Testing.UI.Automation.Runtime.Reporting;

// The system whose cases the tools around a suite read (Reporting:CaseSystem): the steps of its cases for the case
// snapshot and the narration checks, its recordings for the freshness check, and its canonical case ids for both.
// Reporting:CaseSystem names it; unset, it is the one test management provider of the setup that reads cases
// (ITestCaseStepSourceProvider) and whose Reporting:<System> section exists. Two such providers without the setting, a
// name no provider of the setup has, or a provider that reads neither cases nor recordings throw
// UiAutomationSettingsException, whose message names Reporting:CaseSystem. The sources are made from the system's
// section Reporting:<System>, with the services a session gives its providers: the setup's, the run's configuration,
// the store of Recording:Store (made when a provider first asks for IRecordingStore) and the logger. A system whose cases
// are files at hand (ReadsLocalCases, e.g. repository mode) is read without a snapshot, and CanonicalCaseId names a case
// by its own id also for an alias.
public sealed class CaseSystem
{
    private readonly IServiceProvider services;
    private readonly Lazy<ILocalTestCaseStepSource?> localCases;

    private CaseSystem(ITestManagementProvider provider, UiAutomationSettings settings, IUiAutomationSetup setup, ILogger logger)
    {
        Provider = provider;
        Section = settings.Configuration.GetSection($"Reporting:{provider.System}");

        var consumer = setup.Services ?? EmptyServiceProvider.Instance;
        services = new ReporterServices(consumer, settings.Configuration, logger, () => RecordingStoreFactory.Create(settings, setup.RecordingStoreProviders, consumer, logger));
        localCases = new Lazy<ILocalTestCaseStepSource?>(() => ReadsLocalCases ? CreateStepSource() as ILocalTestCaseStepSource : null, LazyThreadSafetyMode.ExecutionAndPublication);
    }

    public ITestManagementProvider Provider { get; }

    public string System => Provider.System;

    // The system's settings, Reporting:<System>.
    public IConfigurationSection Section { get; }

    // Whether CreateStepSource can read the system's cases.
    public bool ReadsCases => Provider is ITestCaseStepSourceProvider;

    // Whether CreateRecordingSource can read the system's recordings.
    public bool ReadsRecordings => Provider is ITestRecordingSourceProvider;

    // Whether the system's cases are files at hand (ITestCaseStepSourceProvider.ReadsLocalCases, e.g. repository mode):
    // the tools read them through CreateStepSource, without a snapshot and without a secret.
    public bool ReadsLocalCases => Provider is ITestCaseStepSourceProvider { ReadsLocalCases: true };

    // The case system of the settings among the setup's providers; throws UiAutomationSettingsException when there is
    // none, as well as for the cases Find throws for.
    public static CaseSystem Resolve(UiAutomationSettings settings, IUiAutomationSetup setup, ILogger? logger = null)
    {
        return Find(settings, setup, logger) ?? throw new UiAutomationSettingsException(NoneMessage(setup));
    }

    // The case system of the settings among the setup's providers, or null when Reporting:CaseSystem is not set and no
    // system that reads cases is configured (e.g. a check that passes with a notice then). Throws
    // UiAutomationSettingsException for two such systems without the setting, and for a setting that names no provider
    // or one that reads neither cases nor recordings.
    public static CaseSystem? Find(UiAutomationSettings settings, IUiAutomationSetup setup, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(setup);

        logger ??= NullLogger.Instance;
        var providers = setup.TestManagementProviders;
        var name = settings.Reporting.CaseSystem?.Trim();
        if (!string.IsNullOrEmpty(name))
        {
            var named = providers.FirstOrDefault(provider => string.Equals(provider.System, name, StringComparison.OrdinalIgnoreCase));
            if (named is null)
            {
                var registered = string.Join(", ", providers.Select(provider => provider.System));
                throw new UiAutomationSettingsException(
                    $"Reporting:CaseSystem names '{name}', but no test management provider of the setup has that system; registered: {(registered.Length == 0 ? "none" : registered)}.");
            }

            if (named is not ITestCaseStepSourceProvider and not ITestRecordingSourceProvider)
            {
                throw new UiAutomationSettingsException($"Reporting:CaseSystem names '{named.System}', whose provider reads neither cases nor recordings.");
            }

            return new CaseSystem(named, settings, setup, logger);
        }

        var reporting = settings.Configuration.GetSection("Reporting");
        var configured = providers
            .OfType<ITestCaseStepSourceProvider>()
            .Where(provider => reporting.GetSection(provider.System).Exists())
            .DistinctBy(provider => provider.System, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        return configured.Length switch
        {
            0 => null,
            1 => new CaseSystem(configured[0], settings, setup, logger),
            _ => throw new UiAutomationSettingsException(
                $"Reporting:CaseSystem is not set, and {configured.Length} configured systems read cases: {string.Join(", ", configured.Select(provider => provider.System))}; set Reporting:CaseSystem to the system whose cases the tools read."),
        };
    }

    // The id in the system's canonical form; null when it is not one of the system's ids.
    public string? NormalizeCaseId(string id)
    {
        return Provider.NormalizeCaseId(id);
    }

    // The id of a case as the tools compare it: for a system whose cases are at hand (ReadsLocalCases), the id of the case
    // that has the id or alias (ILocalTestCaseStepSource.FindCaseId, e.g. SCH-TYP-06 for 491; its step source is made at
    // the first ask), else the system's canonical form (NormalizeCaseId); null when it is not one of the system's ids.
    // Throws UiAutomationSettingsException when the local step source cannot be made.
    public string? CanonicalCaseId(string id)
    {
        ArgumentNullException.ThrowIfNull(id);

        if (localCases.Value?.FindCaseId(id) is { } found)
        {
            return found;
        }

        return NormalizeCaseId(id);
    }

    // The system's cases with their titles, links and steps; throws UiAutomationSettingsException when the system reads
    // no cases or its provider refuses its section.
    public ITestCaseStepSource CreateStepSource()
    {
        if (Provider is not ITestCaseStepSourceProvider provider)
        {
            throw new UiAutomationSettingsException($"The case system {System} (Reporting:CaseSystem) reads no cases: its provider is no ITestCaseStepSourceProvider.");
        }

        return Create(() => provider.CreateStepSource(services, Section));
    }

    // The system's recordings; throws UiAutomationSettingsException when the system reads no recordings or its provider
    // refuses its section.
    public ITestRecordingSource CreateRecordingSource()
    {
        if (Provider is not ITestRecordingSourceProvider provider)
        {
            throw new UiAutomationSettingsException($"The case system {System} (Reporting:CaseSystem) reads no recordings: its provider is no ITestRecordingSourceProvider.");
        }

        return Create(() => provider.CreateRecordingSource(services, Section));
    }

    private static string NoneMessage(IUiAutomationSetup setup)
    {
        var readers = string.Join(", ", setup.TestManagementProviders.OfType<ITestCaseStepSourceProvider>().Select(provider => provider.System));
        return readers.Length == 0
            ? "No system reads the cases of the tests: the setup registers no test management provider that reads cases (ITestCaseStepSourceProvider)."
            : $"No system reads the cases of the tests: configure Reporting:<System> of one of: {readers}, or set Reporting:CaseSystem.";
    }

    private T Create<T>(Func<T> create)
    {
        try
        {
            return create();
        }
        catch (Exception exception) when (exception is not UiAutomationSettingsException)
        {
            throw new UiAutomationSettingsException($"Reporting:{System}: {exception.Message}", exception);
        }
    }
}
