using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace _42.Crumble;

public static class EntryPoint
{
    /// <summary>
    /// Records each run of a crumb in the table <c>Crumbs</c> of an Azure storage account, which is created when the host
    /// starts. It also stores all inputs and outputs, as blobs in the container <c>crumble-journal</c>, unless
    /// <see cref="TableJournalSettings.IsFullStoreEnabled"/> is <see langword="false"/>.
    /// </summary>
    /// <remarks>
    /// The application also needs a <c>TableServiceClient</c> in its services, and to store inputs and outputs a
    /// <c>BlobServiceClient</c>. Without this one its host does not start, unless it stores none of them.
    /// </remarks>
    public static IServiceCollection AddTableJournal(this IServiceCollection @this, Action<TableJournalSettings>? configure = null)
    {
        @this.AddTableJournalReader(configure);
        @this.AddOptions<TableJournalSettings>().ValidateOnStart();
        @this.TryAddSingleton<JournalGuard>();
        @this.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, TableJournalBootstrap>());
        @this.Replace(ServiceDescriptor.Singleton<IJournalClient, TablesJournalClient>());
        return @this;
    }

    /// <summary>
    /// Adds only <see cref="TablesJournalReader"/>, for a host that reads what the journal of another one has recorded. It
    /// creates nothing in the storage, and records nothing.
    /// </summary>
    /// <remarks>
    /// The application also needs a <c>TableServiceClient</c> in its services, and to read inputs and outputs a
    /// <c>BlobServiceClient</c>. The <see cref="TableJournalSettings.SerializerOptions"/> must be the ones of the journal.
    /// </remarks>
    public static IServiceCollection AddTableJournalReader(this IServiceCollection @this, Action<TableJournalSettings>? configure = null)
    {
        var settings = @this.AddOptions<TableJournalSettings>();

        if (configure is not null)
        {
            settings.Configure(configure);
        }

        @this.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<TableJournalSettings>, TableJournalSettingsValidator>());
        @this.TryAddSingleton<TablesJournalReader>();
        return @this;
    }
}
