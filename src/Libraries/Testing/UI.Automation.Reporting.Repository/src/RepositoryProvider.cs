using System.Collections.Concurrent;
using System.IO.Abstractions;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace _42.Testing.UI.Automation.Reporting.Repository;

// The provider of repository mode, whose system is Repository: the cases are markdown files of the repository
// (RepositoryCaseParser, in the folder of Reporting:Repository:CasesPath), and the recordings go to the recording store
// (Recording:Store, IRecordingStore of the services). The consumer registers Instance with its setup
// (IUiAutomationSetup.TestManagementProviders), next to Testiny's or alone. From the Reporting:Repository section
// (RepositoryOptions) it makes:
// - the step source (RepositoryStepSource): the cases with their titles, links and steps;
// - the publisher (RepositoryRecordingPublisher), into the store under <case id>/; without Recording:Store it refuses
//   with a message that names the setting;
// - the recording source (RepositoryRecordingSource), over the store, refused alike without one;
// - the reporter (RepositoryRunReporter): with Reporting:Repository:Runs, the run's results.jsonl and summary.md in the
//   store at its end (refused without a store); without it, a reporter that writes nothing.
// The case files are read once per session (per instance of the services the runtime gives its providers), so their
// problems are logged once; a file that does not parse is a warning that names it and its line, and its case has no
// steps. From the services it takes, when there: IFileSystem, ILoggerFactory, the run's IConfiguration (its
// Recording:Commit names the run's folder) and IRecordingStore. Its case ids are the cases' references: NormalizeCaseId
// is the trimmed id when it can be a case's id (RecordingSetName.IsCaseId), and null otherwise; an alias resolves to its
// case through the step source (RepositoryStepSource.FindCaseId), which the tools of a case system use
// (CaseSystem.CanonicalCaseId of the runtime).
public sealed class RepositoryProvider : ITestRunReporterProvider, ITestCaseStepSourceProvider, ITestRecordingPublisherProvider, ITestRecordingSourceProvider
{
    public const string SystemName = "Repository";

    private readonly ConditionalWeakTable<IServiceProvider, ConcurrentDictionary<string, Lazy<RepositoryCaseCatalog>>> sessions = new();

    // baseDirectory: what a relative CasesPath is relative to; the directory of the test assembly
    // (AppContext.BaseDirectory) when null.
    public RepositoryProvider(string? baseDirectory = null)
    {
        BaseDirectory = string.IsNullOrWhiteSpace(baseDirectory) ? AppContext.BaseDirectory : baseDirectory;
    }

    public static RepositoryProvider Instance { get; } = new();

    public string System => SystemName;

    // The case files are at hand: the tools around a suite read them through the step source (an
    // ILocalTestCaseStepSource), with no snapshot and no secret.
    public bool ReadsLocalCases => true;

    public string BaseDirectory { get; }

    // The options of the section; throws InvalidOperationException with every validation error.
    public static RepositoryOptions BindOptions(IConfiguration section)
    {
        ArgumentNullException.ThrowIfNull(section);

        var options = new RepositoryOptions();
        section.Bind(options);

        var errors = options.Validate((section as IConfigurationSection)?.Path ?? RepositoryOptions.SectionName);
        if (errors.Count > 0)
        {
            throw new InvalidOperationException(string.Join(" ", errors));
        }

        return options;
    }

    // The trimmed id when it can be the id of a case, e.g. SCH-TYP-06 or 491; null otherwise.
    public string? NormalizeCaseId(string id)
    {
        ArgumentNullException.ThrowIfNull(id);

        var trimmed = id.Trim();
        return RecordingSetName.IsCaseId(trimmed) ? trimmed : null;
    }

    // The full path of the cases folder of the options.
    public string CasesPathOf(RepositoryOptions options, IFileSystem? fileSystem = null)
    {
        ArgumentNullException.ThrowIfNull(options);

        fileSystem ??= new FileSystem();
        return fileSystem.Path.GetFullPath(fileSystem.Path.Combine(BaseDirectory, options.CasesPath.Trim()));
    }

    public ITestRunReporter Create(IServiceProvider services, IConfiguration section, TestRunDescriptor run)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(run);

        var options = BindOptions(section);
        var logger = LoggerOf(services);
        if (!options.Runs)
        {
            return new RepositoryRunReporter(null, () => RepositoryCaseCatalog.Empty(string.Empty), options, RepositoryRunReporter.ShortCommit(null), logger);
        }

        var store = StoreOf(services, $"writes the runs ({RepositoryOptions.SectionName}:Runs) into");
        var recordingCommit = (services.GetService(typeof(IConfiguration)) as IConfiguration)?["Recording:Commit"];
        var commit = string.IsNullOrWhiteSpace(recordingCommit) ? run.Properties.GetValueOrDefault(TestRunProperties.Sha) : recordingCommit;
        return new RepositoryRunReporter(store, CasesOf(services, options, logger), options, RepositoryRunReporter.ShortCommit(commit), logger);
    }

    public ITestCaseStepSource CreateStepSource(IServiceProvider services, IConfiguration section)
    {
        ArgumentNullException.ThrowIfNull(services);

        var options = BindOptions(section);
        return new RepositoryStepSource(CasesOf(services, options, LoggerOf(services)), options);
    }

    public ITestRecordingPublisher CreateRecordingPublisher(IServiceProvider services, IConfiguration section)
    {
        ArgumentNullException.ThrowIfNull(services);

        var options = BindOptions(section);
        var store = StoreOf(services, "publishes the recordings into");
        return new RepositoryRecordingPublisher(store, CasesOf(services, options, LoggerOf(services)), FileSystemOf(services));
    }

    public ITestRecordingSource CreateRecordingSource(IServiceProvider services, IConfiguration section)
    {
        ArgumentNullException.ThrowIfNull(services);

        var options = BindOptions(section);
        var store = StoreOf(services, "reads the recordings from");
        return new RepositoryRecordingSource(store, CasesOf(services, options, LoggerOf(services)));
    }

    // purpose: what repository mode does with the store, e.g. "publishes the recordings into".
    private static IRecordingStore StoreOf(IServiceProvider services, string purpose)
    {
        return services.GetService(typeof(IRecordingStore)) as IRecordingStore
            ?? throw new InvalidOperationException($"Repository mode {purpose} the recording store, and Recording:Store is not configured; set Recording:Store:Kind to Folder (with Recording:Store:Folder:Path) or to a registered kind such as AzureBlob (with Recording:Store:AzureBlob:ContainerUrl).");
    }

    private static IFileSystem FileSystemOf(IServiceProvider services)
    {
        return services.GetService(typeof(IFileSystem)) as IFileSystem ?? new FileSystem();
    }

    private static ILogger LoggerOf(IServiceProvider services)
    {
        return (ILogger?)(services.GetService(typeof(ILoggerFactory)) as ILoggerFactory)?.CreateLogger<RepositoryProvider>() ?? NullLogger.Instance;
    }

    private static RepositoryCaseCatalog Load(string root, IFileSystem fileSystem, ILogger logger)
    {
        var catalog = RepositoryCases.Load(root, fileSystem);
        if (!catalog.Exists)
        {
            logger.LogWarning("The cases folder {Path} ({Section}:CasesPath) does not exist, so the repository has no cases.", root, RepositoryOptions.SectionName);
        }

        foreach (var problem in catalog.Problems)
        {
            logger.LogWarning("The case file {File} of {Path} has a problem{Line}: {Message} (a case whose body does not parse has no steps).", problem.Path, root, problem.Line is { } line ? $" at line {line}" : string.Empty, problem.Message);
        }

        return catalog;
    }

    // The cases of the session's services, read at the first ask and kept for the session.
    private Func<RepositoryCaseCatalog> CasesOf(IServiceProvider services, RepositoryOptions options, ILogger logger)
    {
        var fileSystem = FileSystemOf(services);
        var root = CasesPathOf(options, fileSystem);
        var lazy = sessions.GetOrCreateValue(services).GetOrAdd(root, path => new Lazy<RepositoryCaseCatalog>(() => Load(path, fileSystem, logger), LazyThreadSafetyMode.ExecutionAndPublication));
        return () => lazy.Value;
    }
}
