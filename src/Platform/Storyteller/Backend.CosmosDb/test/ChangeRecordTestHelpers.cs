#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using _42.Platform.Storyteller.ChangeEvents;
using _42.Platform.Storyteller.Entities.ChangeEvents;
using FluentAssertions;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace _42.Platform.Storyteller.Backend.CosmosDb.UnitTests;

// Reads back the change records the writes of a test left in the container organizations, and checks the raw JSON of
// every record it reads against what no record may hold. The tests of the records build their services with
// EnabledRecorder, so they write records also in a run whose shared services have change events off.
internal static class ChangeRecordTestHelpers
{
    // The property names that never belong to a record, at any depth: content, values and secret material, calculated
    // documents and display names.
    public static readonly IReadOnlyList<string> DeniedNames =
    [
        "Content", "Value", "Values", "Encrypted", "WrappedKey", "Ciphertext", "Nonce", "Length", "Recipients", "CalculatedContent", "Name",
    ];

    // The top-level properties the listings filter on, which would put a record into their results.
    public static readonly IReadOnlyList<string> ListedNames = ["ViewName", "AnnotationType", "Status", "Entries", "Content", "Protection"];

    // Dates stay strings: the record's time is an ISO string, read as it was written.
    private static readonly JsonSerializer Serializer = JsonSerializer.Create(new JsonSerializerSettings { DateParseHandling = DateParseHandling.None });

    // A recorder that is off, as in a deployment without change events.
    public static ChangeRecorder DisabledRecorder() => new(Options.Create(new ChangeEventsOptions()));

    // A recorder that is on, whatever the shared services do; the logger sees the records that fail after their change.
    public static ChangeRecorder EnabledRecorder(ILogger<ChangeRecorder>? logger = null) => new(Options.Create(new ChangeEventsOptions { Enabled = true }), logger: logger);

    // The records of one partition, in the order of their times.
    public static async Task<IReadOnlyList<ChangeRecordEntity>> ReadChangeRecordsAsync(this ITestContext context, string partitionKey, string organization = TestConstants.Organization)
    {
        var items = await context.ReadRawChangeRecordsAsync(partitionKey, organization);
        return ToRecords(items);
    }

    public static async Task<IReadOnlyList<ChangeRecordEntity>> ReadChangeRecordsAsync(this ITestContext context, FullKey key)
    {
        return await context.ReadChangeRecordsAsync(key.GetPartitionKey(), key.OrganizationName);
    }

    // The raw items of the records of one partition, each checked against the deny list.
    public static Task<IReadOnlyList<JObject>> ReadRawChangeRecordsAsync(this ITestContext context, string partitionKey, string organization = TestConstants.Organization)
    {
        return context.QueryChangeRecordsAsync(organization, partitionKey, project: null);
    }

    // The records of every partition of a project, in the order of their times.
    public static async Task<IReadOnlyList<ChangeRecordEntity>> ReadProjectChangeRecordsAsync(this ITestContext context, string project, string organization = TestConstants.Organization)
    {
        return ToRecords(await context.ReadRawProjectChangeRecordsAsync(project, organization));
    }

    public static Task<IReadOnlyList<JObject>> ReadRawProjectChangeRecordsAsync(this ITestContext context, string project, string organization = TestConstants.Organization)
    {
        return context.QueryChangeRecordsAsync(organization, partitionKey: null, project);
    }

    // Every record of the organization, of every test that ran before in the suite's database.
    public static Task<IReadOnlyList<JObject>> ReadRawOrganizationChangeRecordsAsync(this ITestContext context, string organization = TestConstants.Organization)
    {
        return context.QueryChangeRecordsAsync(organization, partitionKey: null, project: null);
    }

    // Everything a record must not be: a holder of any content, or an item a listing would return.
    public static void ShouldHoldNoContent(JObject item)
    {
        var names = item.DescendantsAndSelf().OfType<JProperty>().Select(property => property.Name).ToList();

        names.Should().NotContain(name => DeniedNames.Contains(name, StringComparer.OrdinalIgnoreCase), "a change record names keys, never their content: {0}", item);
        item.Properties().Select(property => property.Name).Should().NotContain(ListedNames, "a listing filters on them");
        item.Value<string>("id").Should().StartWith(ChangeRecordIds.Prefix);
        item.Value<string>("RecordKind").Should().Be(ChangeRecordEntity.Kind);
    }

    public static IReadOnlyList<ChangeEntry> Entries(this IEnumerable<ChangeRecordEntity> records)
    {
        return records.SelectMany(record => record.Changes).ToList();
    }

    // The ids of the batch's patches as the keys of their configurations ({view}.cnf.{key}).
    public static IReadOnlyList<string> PatchedKeys(this RecordedBatch batch, string view)
    {
        var prefix = $"{view}.cnf.";
        return batch.Writes
            .Where(operation => operation.Kind == BatchOperationKind.Patch)
            .Select(operation => operation.Id[prefix.Length..])
            .ToList();
    }

    // The record of a batch is its last operation: every other operation keeps its index.
    public static string RecordIdOf(this RecordedBatch batch)
    {
        batch.Operations.Where(operation => operation.IsChangeRecord).Should().ContainSingle("a batch holds one record of its changes");
        batch.Operations[^1].IsChangeRecord.Should().BeTrue("the record is the last operation of its batch");
        return batch.Operations[^1].Id;
    }

    private static IReadOnlyList<ChangeRecordEntity> ToRecords(IEnumerable<JObject> items)
    {
        return items
            .Select(item => item.ToObject<ChangeRecordEntity>(Serializer)!)
            .OrderBy(record => record.Time, StringComparer.Ordinal)
            .ThenBy(record => record.Id, StringComparer.Ordinal)
            .ToList();
    }

    // One partition, or every partition of the organization (filtered by the project); the stream keeps the dates as
    // they were written.
    private static async Task<IReadOnlyList<JObject>> QueryChangeRecordsAsync(this ITestContext context, string organization, string? partitionKey, string? project)
    {
        var repository = context.Services.GetRequiredService<IContainerRepositoryProvider>().GetOrganizationContainer(organization);

        // the prefix alone is not enough: the items of a view named "chg" have ids "chg.{key}" too
        const string records = "SELECT * FROM c WHERE c.Organization = @organization AND STARTSWITH(c.id, @prefix) AND c.RecordKind = @kind";
        var query = repository
            .WithOrganization(new QueryDefinition(project is null ? records : $"{records} AND c.Project = @project"))
            .WithParameter("@prefix", ChangeRecordIds.Prefix)
            .WithParameter("@kind", ChangeRecordEntity.Kind);

        if (project is not null)
        {
            query = query.WithParameter("@project", project);
        }

        using var iterator = repository.Container.GetItemQueryStreamIterator(query, requestOptions: repository.QueryOptions(partitionKey));
        var items = new List<JObject>();

        while (iterator.HasMoreResults)
        {
            using var response = await iterator.ReadNextAsync();
            response.EnsureSuccessStatusCode();
            using var reader = new JsonTextReader(new StreamReader(response.Content)) { DateParseHandling = DateParseHandling.None };
            var page = JObject.Load(reader);
            items.AddRange(page["Documents"]!.Children<JObject>());
        }

        foreach (var item in items)
        {
            ShouldHoldNoContent(item);
        }

        return items;
    }
}
