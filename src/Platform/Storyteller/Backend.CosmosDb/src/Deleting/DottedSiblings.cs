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
// their partitions start with the project's prefix "{project}." too, so a query by that prefix needs the owner of each
// item. The partition alone does not tell it: "web.kv.default" holds the key/value pairs of "web", also next to a project
// "web.kv", whose own prefix it has. The items of annotations, configurations, schemas, templates, key/values, usage and
// transfers name their project; the others (registrations and seed records of views, machines, shared certificates and
// issuers) don't, and belong to the project unless their partition is a sibling's. The purge, the preview, the lookup of a
// view and the discovery of views share this filter, so what is counted or found of a project is what its purge removes.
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

    // The condition (with its " AND ") of the project's own items among those of its prefix "{project}."; Parameters (or
    // Apply) binds the project and the siblings.
    public static string Conditions(int count)
    {
        var siblings = string.Concat(Enumerable.Range(0, count).Select(index => $" AND NOT STARTSWITH(c.PartitionKey, @sibling{index})"));
        return $" AND (c.ProjectName = @ownerProject OR (NOT IS_DEFINED(c.ProjectName){siblings}))";
    }

    // @siblingN is the prefix of the sibling's partitions, "{sibling}.".
    public static IEnumerable<(string Name, object? Value)> Parameters(string project, IReadOnlyList<string> siblings)
    {
        return siblings
            .Select((sibling, index) => ($"@sibling{index}", (object?)$"{sibling}."))
            .Prepend(("@ownerProject", project));
    }

    public static QueryDefinition Apply(QueryDefinition query, string project, IReadOnlyList<string> siblings)
    {
        foreach (var (name, value) in Parameters(project, siblings))
        {
            query = query.WithParameter(name, value);
        }

        return query;
    }

    private sealed record QueryPage(List<string>? Documents);
}
