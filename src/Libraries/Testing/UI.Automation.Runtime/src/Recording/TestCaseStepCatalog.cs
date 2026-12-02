using System.Collections.Concurrent;
using _42.Testing.UI.Automation.Runtime.Reporting;
using _42.Testing.UI.Automation.Runtime.Settings;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace _42.Testing.UI.Automation.Runtime.Recording;

// The steps of the cases the tests link ([TestCase]), read once per case from the step sources of the session: every
// reporter provider that is also an ITestCaseStepSourceProvider and whose Reporting:<System> section is configured,
// whether or not the run is reported. A source that cannot be created or read leaves the expected results out (a
// warning per case), it never fails a test.
public sealed class TestCaseStepCatalog
{
    private readonly IReadOnlyList<ITestCaseStepSource> sources;
    private readonly ILogger logger;
    private readonly ConcurrentDictionary<(string System, string Id), Lazy<Task<IReadOnlyList<TestCaseStep>>>> cases = new();

    public TestCaseStepCatalog(IReadOnlyList<ITestCaseStepSource> sources, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(logger);

        this.sources = sources;
        this.logger = logger;
    }

    public IReadOnlyList<ITestCaseStepSource> Sources => sources;

    // Null without a step source: nothing to look up.
    public static TestCaseStepCatalog? Create(UiAutomationSettings settings, IReadOnlyList<ITestRunReporterProvider> providers, IServiceProvider services, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(providers);
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(logger);

        var created = new List<ITestCaseStepSource>();
        var reporterServices = new ReporterServices(services, settings.Configuration, logger);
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
                var steps = await ReadAsync(source, link.Id, cancellationToken);
                if (steps.FirstOrDefault(step => step.Number == number) is { } step)
                {
                    return step;
                }
            }
        }

        return null;
    }

    private async Task<IReadOnlyList<TestCaseStep>> ReadAsync(ITestCaseStepSource source, string id, CancellationToken cancellationToken)
    {
        var lazy = cases.GetOrAdd((source.System, id), key => new Lazy<Task<IReadOnlyList<TestCaseStep>>>(() => ReadOnceAsync(source, key.Id)));
        return await lazy.Value.WaitAsync(cancellationToken);
    }

    private async Task<IReadOnlyList<TestCaseStep>> ReadOnceAsync(ITestCaseStepSource source, string id)
    {
        try
        {
            return await source.GetStepsAsync(id, CancellationToken.None);
        }
        catch (Exception exception)
        {
            logger.LogWarning("The steps of {System} case {Id} could not be read, so its recording shows no expected results: {Message}", source.System, id, exception.Message);
            return [];
        }
    }
}
