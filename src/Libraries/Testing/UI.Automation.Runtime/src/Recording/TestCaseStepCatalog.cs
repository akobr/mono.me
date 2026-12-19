using System.Collections.Concurrent;
using _42.Testing.UI.Automation.Runtime.Reporting;
using _42.Testing.UI.Automation.Runtime.Settings;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace _42.Testing.UI.Automation.Runtime.Recording;

// The steps of the cases the tests link ([TestCase]), with each case's title and link, read once per case from the step
// sources of the session: every test management provider that reads cases (ITestCaseStepSourceProvider) and whose
// Reporting:<System> section is configured, whether or not the run is reported or the provider reports runs. A source
// that cannot be created or read leaves the expected results out (a warning per case), it never fails a test.
public sealed class TestCaseStepCatalog
{
    private readonly IReadOnlyList<ITestCaseStepSource> sources;
    private readonly ILogger logger;
    private readonly ConcurrentDictionary<(string System, string Id), Lazy<Task<TestCaseDetails?>>> cases = new();

    public TestCaseStepCatalog(IReadOnlyList<ITestCaseStepSource> sources, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(logger);

        this.sources = sources;
        this.logger = logger;
    }

    public IReadOnlyList<ITestCaseStepSource> Sources => sources;

    // Null without a step source: nothing to look up.
    public static TestCaseStepCatalog? Create(UiAutomationSettings settings, IReadOnlyList<ITestManagementProvider> providers, IServiceProvider services, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(providers);
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(logger);

        var created = new List<ITestCaseStepSource>();
        var reporterServices = ReporterServices.For(services, settings.Configuration, logger);
        foreach (var provider in providers.OfType<ITestCaseStepSourceProvider>())
        {
            var section = settings.Configuration.GetSection($"Reporting:{provider.System}");
            if (!section.Exists())
            {
                continue;
            }

            try
            {
                created.Add(provider.CreateStepSource(reporterServices, section));
            }
            catch (Exception exception)
            {
                logger.LogWarning("The steps of {System} cases are not read, so the recordings show no expected results: {Message}", provider.System, exception.Message);
            }
        }

        return created.Count == 0 ? null : new TestCaseStepCatalog(created, logger);
    }

    // The step of a case the test links, from the first source whose system the link applies to; null when there is
    // none or the case could not be read.
    public async Task<TestCaseStep?> FindAsync(TestIdentity test, int number, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(test);

        foreach (var link in test.Cases)
        {
            foreach (var source in sources.Where(source => link.AppliesTo(source.System)))
            {
                var details = await ReadAsync(source, link.Id, cancellationToken);
                if (details?.Steps.FirstOrDefault(step => step.Number == number) is { } step)
                {
                    return step;
                }
            }
        }

        return null;
    }

    // The case a link names, with its title and link, from the first source whose system the link applies to and that
    // has it; null when none has it or it could not be read.
    public async Task<TestCaseDetails?> FindCaseAsync(TestCaseLink link, CancellationToken cancellationToken = default)
    {
        return (await FindLinkedCaseAsync(link, cancellationToken))?.Details;
    }

    // The case a link names as FindCaseAsync finds it, with the system of the source that has it.
    public async Task<LinkedCase?> FindLinkedCaseAsync(TestCaseLink link, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(link);

        foreach (var source in sources.Where(source => link.AppliesTo(source.System)))
        {
            if (await ReadAsync(source, link.Id, cancellationToken) is { } details)
            {
                return new LinkedCase(source.System, details);
            }
        }

        return null;
    }

    private async Task<TestCaseDetails?> ReadAsync(ITestCaseStepSource source, string id, CancellationToken cancellationToken)
    {
        var lazy = cases.GetOrAdd((source.System, id), key => new Lazy<Task<TestCaseDetails?>>(() => ReadOnceAsync(source, key.Id)));
        return await lazy.Value.WaitAsync(cancellationToken);
    }

    private async Task<TestCaseDetails?> ReadOnceAsync(ITestCaseStepSource source, string id)
    {
        try
        {
            return await source.GetCaseAsync(id, CancellationToken.None);
        }
        catch (Exception exception)
        {
            logger.LogWarning("The steps of {System} case {Id} could not be read, so its recording shows no expected results: {Message}", source.System, id, exception.Message);
            return null;
        }
    }
}
