using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using _42.Utils.Async;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Options;

namespace _42.Platform.Storyteller;

public class ContainerFactory : IContainerFactory
{
    // The container organizations: TTL on without a default expiry (only items with a ttl expire: versions, and the
    // items of soft-deleted annotations), and the audit entries left out of the index.
    public const string AuditEntriesPath = "/Entries/*";

    // The entries of the change records: the change-feed consumer reads a record whole and nothing queries its entries.
    public const string ChangeRecordEntriesPath = "/Changes/*";

    // The container events: the events of a log segment are read with it and never queried.
    public const string ChangeEventsPath = "/Events/*";

    // The container leases: the change-feed trigger requires its leases partitioned by /id.
    public const string LeasesPartitionKeyPath = "/id";

    // The audit stamps and actors are read with their items but never filtered or sorted on, so they stay out of the
    // index, where they would cost index terms on every write (on the emulator, an annotation write drops from about
    // 15 to 10 RU). Only the deletion times stay indexed: the deleted listings filter and sort on them.
    public static readonly IReadOnlyList<string> AuditStampPaths =
    [
        "/Created/*",
        "/Modified/*",
        "/Deleted/By/*",
        "/Deletion/DeletedBy/*",
        "/Actor/*",
    ];

    // The hierarchical partition key of the container organizations: the organization, then the partition each item has
    // always had ({project}.rst.{name}, {project}.kv.{view}, ...).
    public static readonly IReadOnlyList<string> OrganizationsPartitionKeyPaths =
    [
        OrganizationKeys.OrganizationPath,
        OrganizationKeys.PartitionKeyPath,
    ];

    private readonly ICosmosClientProvider _cosmosClientProvider;
    private readonly CosmosDbOptions _options;
    private readonly AsyncLazy<Database> _database;

    public ContainerFactory(ICosmosClientProvider cosmosClientProvider, IOptions<CosmosDbOptions> options)
    {
        _cosmosClientProvider = cosmosClientProvider;
        _options = options.Value;
        _database = new AsyncLazy<Database>(BuildDatabase);
    }

    // The containers organizations, events and leases get their keys and settings; any other container (core) the
    // single path /PartitionKey, the default indexing and TTL on without a default expiry: only the access audit records
    // have a ttl there. An existing core container created before gets TTL on now (DbCreator runs this on every start).
    public async Task<Container> CreateContainerIfNotExistsAsync(string containerName)
    {
        switch (containerName)
        {
            case CosmosConstants.OrganizationsContainerName:
                return await EnsureOrganizationsContainerAsync();
            case CosmosConstants.EventsContainerName:
                return await EnsureEventsContainerAsync();
            case CosmosConstants.LeasesContainerName:
                return await EnsureLeasesContainerAsync();
        }

        var database = await _database;
        var properties = new ContainerProperties(containerName, OrganizationKeys.PartitionKeyPath) { DefaultTimeToLive = -1 };
        var containerResult = await database.CreateContainerIfNotExistsAsync(properties);

        if (containerResult.StatusCode != HttpStatusCode.Created)
        {
            var stored = containerResult.Resource;

            if (ApplyTimeToLive(stored))
            {
                await containerResult.Container.ReplaceContainerAsync(stored);
            }
        }

        return containerResult.Container;
    }

    public async Task<Container> EnsureOrganizationsContainerAsync()
    {
        var database = await _database;
        var properties = new ContainerProperties(CosmosConstants.OrganizationsContainerName, OrganizationsPartitionKeyPaths.ToList());
        ApplySettings(properties);

        var containerResult = await database.CreateContainerIfNotExistsAsync(properties);

        // an existing container keeps its definition: one created before the settings existed gets them now
        await EnsureContainerSettingsAsync(containerResult.Container);
        return containerResult.Container;
    }

    // Containers created before the settings existed get them on the next start of DbCreator.
    public Task EnsureContainerSettingsAsync(Container container)
    {
        return EnsureSettingsAsync(container, ApplySettings);
    }

    // The logs of the views (and, later, the webhooks and their cursors): keyed like organizations, TTL on without a
    // default expiry (the segments of a log expire, its head never does), and the events of the segments out of the
    // index. On the database's shared throughput.
    public async Task<Container> EnsureEventsContainerAsync()
    {
        var database = await _database;
        var properties = new ContainerProperties(CosmosConstants.EventsContainerName, OrganizationsPartitionKeyPaths.ToList());
        ApplyEventsSettings(properties);

        var containerResult = await database.CreateContainerIfNotExistsAsync(properties);

        // an existing container keeps its definition: one created before a setting existed gets it now
        await EnsureSettingsAsync(containerResult.Container, ApplyEventsSettings);
        return containerResult.Container;
    }

    // The leases of the change-feed trigger, which never creates the container itself (CreateLeaseContainerIfNotExists
    // is off: a deployment without the feature starts no listener). On the database's shared throughput; the trigger
    // writes and deletes its leases, nothing expires.
    public async Task<Container> EnsureLeasesContainerAsync()
    {
        var database = await _database;
        var properties = new ContainerProperties(CosmosConstants.LeasesContainerName, LeasesPartitionKeyPath);
        var containerResult = await database.CreateContainerIfNotExistsAsync(properties);
        return containerResult.Container;
    }

    // Reads only: the database is not created when it is missing.
    public async Task<IReadOnlyList<string>> FindLayoutProblemsAsync()
    {
        var problems = new List<string>();
        var database = _cosmosClientProvider.Client.GetDatabase(CosmosConstants.DatabaseName);
        var containers = new List<ContainerProperties>();

        try
        {
            using var iterator = database.GetContainerQueryIterator<ContainerProperties>();

            while (iterator.HasMoreResults)
            {
                containers.AddRange(await iterator.ReadNextAsync());
            }
        }
        catch (CosmosException exception) when (exception.StatusCode == HttpStatusCode.NotFound)
        {
            return problems;
        }

        foreach (var properties in containers.OrderBy(properties => properties.Id, StringComparer.Ordinal))
        {
            if (properties.Id.StartsWith(CosmosConstants.LegacyOrganizationContainerNamePrefix, StringComparison.Ordinal))
            {
                problems.Add($"The container '{properties.Id}' holds one organization in the layout before the shared container '{CosmosConstants.OrganizationsContainerName}'.");
            }
            else if ((properties.Id is CosmosConstants.OrganizationsContainerName or CosmosConstants.EventsContainerName)
                     && !HasOrganizationsPartitionKey(properties))
            {
                problems.Add($"The container '{properties.Id}' is partitioned by {string.Join(", ", GetPartitionKeyPaths(properties))}, not by {string.Join(", ", OrganizationsPartitionKeyPaths)}.");
            }
            else if (string.Equals(properties.Id, CosmosConstants.LeasesContainerName, StringComparison.Ordinal)
                     && !GetPartitionKeyPaths(properties).SequenceEqual([LeasesPartitionKeyPath], StringComparer.Ordinal))
            {
                problems.Add($"The container '{properties.Id}' is partitioned by {string.Join(", ", GetPartitionKeyPaths(properties))}, not by {LeasesPartitionKeyPath}.");
            }
        }

        return problems;
    }

    // Names of the containers of the platform database.
    public async Task<IReadOnlyList<string>> GetContainerNamesAsync()
    {
        var database = await _database;
        var names = new List<string>();
        using var iterator = database.GetContainerQueryIterator<ContainerProperties>();

        while (iterator.HasMoreResults)
        {
            names.AddRange((await iterator.ReadNextAsync()).Select(properties => properties.Id));
        }

        return names;
    }

    private static bool HasOrganizationsPartitionKey(ContainerProperties properties)
    {
        return properties.PartitionKeyPaths is { } paths
               && paths.SequenceEqual(OrganizationsPartitionKeyPaths, StringComparer.Ordinal);
    }

    private static IReadOnlyList<string> GetPartitionKeyPaths(ContainerProperties properties)
    {
        return properties.PartitionKeyPaths is { Count: > 0 } paths ? paths : [properties.PartitionKeyPath];
    }

    private static async Task EnsureSettingsAsync(Container container, Func<ContainerProperties, bool> applySettings)
    {
        var response = await container.ReadContainerAsync();
        var properties = response.Resource;

        if (applySettings(properties))
        {
            await container.ReplaceContainerAsync(properties);
        }
    }

    // null: TTL off, so the ttl of versions, deleted items and audit records is ignored; positive: every item without
    // its own ttl expires, which active records never may. -1 keeps TTL on with no default expiry. Returns whether it
    // changed anything.
    private static bool ApplyTimeToLive(ContainerProperties properties)
    {
        if (properties.DefaultTimeToLive is null or > 0)
        {
            properties.DefaultTimeToLive = -1;
            return true;
        }

        return false;
    }

    // The container organizations. Returns whether anything changed.
    private static bool ApplySettings(ContainerProperties properties)
    {
        var changed = ApplyTimeToLive(properties);
        return ApplyIndexing(properties, AuditStampPaths.Prepend(AuditEntriesPath).Append(ChangeRecordEntriesPath)) || changed;
    }

    // The container events. Returns whether anything changed.
    private static bool ApplyEventsSettings(ContainerProperties properties)
    {
        var changed = ApplyTimeToLive(properties);
        return ApplyIndexing(properties, [ChangeEventsPath]) || changed;
    }

    // Everything indexed but the excluded paths. Returns whether anything changed.
    private static bool ApplyIndexing(ContainerProperties properties, IEnumerable<string> excludedPaths)
    {
        var changed = false;
        var policy = properties.IndexingPolicy;

        if (policy.IncludedPaths.Count == 0)
        {
            policy.IncludedPaths.Add(new IncludedPath { Path = "/*" });
            changed = true;
        }

        foreach (var excludedPath in excludedPaths)
        {
            if (!policy.ExcludedPaths.Any(path => string.Equals(path.Path, excludedPath, StringComparison.Ordinal)))
            {
                policy.ExcludedPaths.Add(new ExcludedPath { Path = excludedPath });
                changed = true;
            }
        }

        return changed;
    }

    private async Task<Database> BuildDatabase()
    {
        ThroughputProperties? throughput = _options.ManualThroughput.HasValue
            ? ThroughputProperties.CreateManualThroughput(_options.ManualThroughput.Value)
            : _options.AutoscaleMaxThroughput.HasValue
                ? ThroughputProperties.CreateAutoscaleThroughput(_options.AutoscaleMaxThroughput.Value)
                : null;

        var databaseResponse = await _cosmosClientProvider.Client.CreateDatabaseIfNotExistsAsync(
            CosmosConstants.DatabaseName,
            throughput);
        return databaseResponse.Database;
    }
}
