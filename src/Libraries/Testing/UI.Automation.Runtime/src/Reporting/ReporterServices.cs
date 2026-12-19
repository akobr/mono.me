using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace _42.Testing.UI.Automation.Runtime.Reporting;

// The services a provider gets: the consumer's (or none), with IConfiguration answered by the run's own configuration,
// so a provider can read the shared Reporting keys (e.g. Reporting:UnmappedTests) next to its section, IRecordingStore
// by the store of Recording:Store when it is configured, and ILoggerFactory, when the consumer has none, by the
// session's logger, so a provider's log reaches the terminal.
internal sealed class ReporterServices : IServiceProvider
{
    private readonly IServiceProvider services;
    private readonly IConfiguration configuration;
    private readonly ILogger logger;
    private readonly Lazy<IRecordingStore?> recordingStore;

    public ReporterServices(IServiceProvider services, IConfiguration configuration, ILogger logger, IRecordingStore? recordingStore = null)
        : this(services, configuration, logger, () => recordingStore)
    {
    }

    // recordingStore: made at the first ask for IRecordingStore; its error (e.g. a store's settings) is thrown there.
    public ReporterServices(IServiceProvider services, IConfiguration configuration, ILogger logger, Func<IRecordingStore?> recordingStore)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(recordingStore);

        this.services = services;
        this.configuration = configuration;
        this.logger = logger;
        this.recordingStore = new Lazy<IRecordingStore?>(recordingStore);
    }

    // The services as they are when they are provider services already (the session's, with its store), else new ones.
    public static ReporterServices For(IServiceProvider services, IConfiguration configuration, ILogger logger)
    {
        return services as ReporterServices ?? new ReporterServices(services, configuration, logger);
    }

    public object? GetService(Type serviceType)
    {
        if (serviceType == typeof(IConfiguration))
        {
            return configuration;
        }

        if (serviceType == typeof(IRecordingStore) && recordingStore.Value is { } store)
        {
            return store;
        }

        var service = services.GetService(serviceType);
        return service is null && serviceType == typeof(ILoggerFactory) ? new SessionLoggerFactory(logger) : service;
    }

    // Every category writes to the session's logger.
    private sealed class SessionLoggerFactory(ILogger logger) : ILoggerFactory
    {
        public ILogger CreateLogger(string categoryName)
        {
            return logger;
        }

        public void AddProvider(ILoggerProvider provider)
        {
        }

        public void Dispose()
        {
        }
    }
}
