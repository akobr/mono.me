using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using _42.Platform.Storyteller.Entities.Access;
using Microsoft.Azure.Cosmos;

namespace _42.Platform.Storyteller.Deleting;

// Projects of an organization whose names start with "{project}." (legacy dotted names, such as "web.v2" next to "web"):
// their partitions start with the project's prefix "{project}." too, so a query of the project's partitions by that
// prefix leaves them out. The purge, the preview, the lookup of a view and the discovery of views share this filter, so
// what is counted or found of a project is what its purge removes.
internal static class DottedSiblings
{
    // The names of the sibling projects, by their points in core "access" (stubs too, as the purge's). The pacer, when
    // given, waits for the charge of every page.
    public static async Task<List<string>> ListAsync(
        Container core,
        string organization,
        string project,
        JsonSerializerOptions serializerOptions,
        RequestUnitPacer? pacer,
        CancellationToken cancellationToken)
    {
        var query = new QueryDefinition(
                "SELECT VALUE c.Key FROM c WHERE STARTSWITH(c.id, @prefix) AND IS_DEFINED(c.Key) AND IS_DEFINED(c.AccessMap)")
            .WithParameter("@prefix", AccessPointDocuments.GetId($"{organization}.{project}."));
        var keys = new List<string>();
        using var iterator = core.GetItemQueryStreamIterator(
            query,
            requestOptions: new QueryRequestOptions { PartitionKey = new PartitionKey(AccessPointEntity.Partition) });

        while (iterator.HasMoreResults)
        {
            using var response = await iterator.ReadNextAsync(cancellationToken);
            response.EnsureSuccessStatusCode();

            if (pacer is not null)
            {
                await pacer.SpendAsync(response.Headers.RequestCharge, cancellationToken);
            }

            var page = await JsonSerializer.DeserializeAsync<QueryPage>(response.Content, serializerOptions, cancellationToken);
            keys.AddRange(page?.Documents ?? []);
        }

        // the ids start with the project's key and a dot: the name follows the organization's
        return keys
            .Select(key => key[(organization.Length + 1)..])
            .Distinct(StringComparer.Ordinal)
            .ToList();
    }

    // The siblings of a project among the names of projects a caller listed already.
    public static List<string> Of(string project, IEnumerable<string> projects)
    {
        return projects
            .Where(other => other.StartsWith($"{project}.", StringComparison.Ordinal))
            .Distinct(StringComparer.Ordinal)
            .ToList();
    }

    // " AND NOT STARTSWITH(c.PartitionKey, @siblingN)" for each sibling; Parameters (or Apply) binds them.
    public static string Conditions(int count)
    {
        return string.Concat(Enumerable.Range(0, count).Select(index => $" AND NOT STARTSWITH(c.PartitionKey, @sibling{index})"));
    }

    // @siblingN is the prefix of the sibling's partitions, "{sibling}.".
    public static IEnumerable<(string Name, object? Value)> Parameters(IReadOnlyList<string> siblings)
    {
        return siblings.Select((sibling, index) => ($"@sibling{index}", (object?)$"{sibling}."));
    }

    public static QueryDefinition Apply(QueryDefinition query, IReadOnlyList<string> siblings)
    {
        foreach (var (name, value) in Parameters(siblings))
        {
            query = query.WithParameter(name, value);
        }

        return query;
    }

    private sealed record QueryPage(List<string>? Documents);
}
