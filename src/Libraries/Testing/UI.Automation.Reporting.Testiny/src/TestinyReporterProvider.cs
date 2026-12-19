using System.Globalization;
using System.IO.Abstractions;
using _42.Testing.UI.Automation.Reporting.Testiny.Api;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace _42.Testing.UI.Automation.Reporting.Testiny;

// The provider of Testiny as a test management system; the consumer registers Instance with its setup
// (IUiAutomationSetup.TestManagementProviders). It creates the Testiny reporter of a run from the Reporting:Testiny
// section. Validation fails with every problem at once (ApiKey and ProjectId first of all). From the services it takes,
// when there: IHttpClientFactory (the named client "Testiny"; else an own HttpClient that the reporter disposes),
// IFileSystem for the artifacts, ILoggerFactory, and the run's IConfiguration, whose Reporting:UnmappedTests turns the
// check of the linked ids on when it is not Ignore. From the same section, whether or not the run is reported, it also
// reads the steps of the project's cases for recordings (CreateStepSource), publishes recordings to the cases
// (CreateRecordingPublisher) and reads them back (CreateRecordingSource). Its case ids are numbers: NormalizeCaseId
// takes the digits of "1234" or "TC-1234" (TestinyCaseIds), and null for any other id, such as SCH-TYP-06.
public sealed class TestinyReporterProvider : ITestRunReporterProvider, ITestCaseStepSourceProvider, ITestRecordingPublisherProvider, ITestRecordingSourceProvider
{
    public const string HttpClientName = "Testiny";

    // The fallback client of the step sources, publishers and recording sources without an IHttpClientFactory, shared by
    // every session of the process; its timeout is RequestTimeoutSeconds per request (the client's own is infinite), and
    // connections are renewed for DNS.
    private static readonly Lazy<HttpClient> SharedStepClient = new(() => new HttpClient(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) }) { Timeout = Timeout.InfiniteTimeSpan });

    public static TestinyReporterProvider Instance { get; } = new();

    public string System => TestinyTestRunReporter.SystemName;

    // The options of the section; throws InvalidOperationException with every validation error.
    public static TestinyOptions BindOptions(IConfiguration section)
    {
        ArgumentNullException.ThrowIfNull(section);

        var options = new TestinyOptions();
        section.Bind(options);

        var errors = options.Validate((section as IConfigurationSection)?.Path ?? TestinyOptions.SectionName);
        if (errors.Count > 0)
        {
            throw new InvalidOperationException(string.Join(" ", errors));
        }

        return options;
    }

    // The digits of a Testiny case id, e.g. "12" for "TC-12"; null for an id that is not Testiny's, such as SCH-TYP-06.
    public string? NormalizeCaseId(string id)
    {
        ArgumentNullException.ThrowIfNull(id);
        return TestinyCaseIds.TryParse(id, out var caseId) ? caseId.ToString(CultureInfo.InvariantCulture) : null;
    }

    public ITestRunReporter Create(IServiceProvider services, IConfiguration section, TestRunDescriptor run)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(run);

        var options = BindOptions(section);
        var validateCaseIds = ValidatesCaseIds(services, section);
        var fileSystem = services.GetService(typeof(IFileSystem)) as IFileSystem;
        var logger = (services.GetService(typeof(ILoggerFactory)) as ILoggerFactory)?.CreateLogger<TestinyTestRunReporter>();

        if (services.GetService(typeof(IHttpClientFactory)) is IHttpClientFactory factory)
        {
            // TestinyClient bounds every request itself (an upload by its size), so the client's 100 s default must not.
            var shared = factory.CreateClient(HttpClientName);
            shared.Timeout = Timeout.InfiniteTimeSpan;
            return new TestinyTestRunReporter(new TestinyClient(shared, options), options, validateCaseIds, fileSystem, logger);
        }

        // The client's own timeout is RequestTimeoutSeconds per request; connections are renewed for DNS changes.
        var owned = new HttpClient(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) }) { Timeout = Timeout.InfiniteTimeSpan };
        return new TestinyTestRunReporter(new TestinyClient(owned, options), options, validateCaseIds, fileSystem, logger, owned);
    }

    // The steps of the cases of Reporting:Testiny:ProjectId; throws InvalidOperationException with every validation error
    // of the section, as Create does.
    public ITestCaseStepSource CreateStepSource(IServiceProvider services, IConfiguration section)
    {
        ArgumentNullException.ThrowIfNull(services);

        var options = BindOptions(section);
        return new TestinyStepSource(new TestinyClient(SessionClient(services), options), options);
    }

    // Publishes recordings as attachments of the cases of Reporting:Testiny:ProjectId; throws InvalidOperationException
    // with every validation error of the section, as Create does.
    public ITestRecordingPublisher CreateRecordingPublisher(IServiceProvider services, IConfiguration section)
    {
        ArgumentNullException.ThrowIfNull(services);

        var options = BindOptions(section);
        var fileSystem = services.GetService(typeof(System.IO.Abstractions.IFileSystem)) as System.IO.Abstractions.IFileSystem;
        return new TestinyRecordingPublisher(new TestinyClient(SessionClient(services), options), options, fileSystem);
    }

    // Reads back the recordings of the cases of Reporting:Testiny:ProjectId, e.g. for the freshness check of recordings;
    // throws InvalidOperationException with every validation error of the section, as Create does.
    public ITestRecordingSource CreateRecordingSource(IServiceProvider services, IConfiguration section)
    {
        ArgumentNullException.ThrowIfNull(services);

        var options = BindOptions(section);
        return new TestinyRecordingSource(new TestinyClient(SessionClient(services), options), options);
    }

    // The named client of IHttpClientFactory, or the process's shared fallback client (the step source, the publisher and
    // the recording source make a few requests per test, so they do not share the reporter's client).
    private static HttpClient SessionClient(IServiceProvider services)
    {
        if (services.GetService(typeof(IHttpClientFactory)) is IHttpClientFactory factory)
        {
            var shared = factory.CreateClient(HttpClientName);
            shared.Timeout = Timeout.InfiniteTimeSpan;
            return shared;
        }

        // One client for the process: a few requests per test, and nothing owns a client per session.
        return SharedStepClient.Value;
    }

    // Reporting:UnmappedTests (the parent of the section) Warn or Fail; Ignore, the default, saves the request.
    private static bool ValidatesCaseIds(IServiceProvider services, IConfiguration section)
    {
        if (services.GetService(typeof(IConfiguration)) is not IConfiguration configuration)
        {
            return false;
        }

        var parent = ConfigurationPath.GetParentPath(section is IConfigurationSection { Path: { } path } ? path : TestinyOptions.SectionName);
        var policy = configuration[string.IsNullOrEmpty(parent) ? "UnmappedTests" : ConfigurationPath.Combine(parent, "UnmappedTests")]?.Trim();
        return !string.IsNullOrEmpty(policy) && !string.Equals(policy, "Ignore", StringComparison.OrdinalIgnoreCase);
    }
}
