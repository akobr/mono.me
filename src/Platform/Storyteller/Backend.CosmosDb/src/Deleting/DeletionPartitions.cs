using System;
using System.Collections.Generic;
using System.Linq;

namespace _42.Platform.Storyteller.Deleting;

// The kind of a partition of a project in the container organizations, for the counts of a purge's report: the segment
// after "{project}." (rst, sbt, template, schema, meta, kv, audit, usage, transfer, access, federation), "other" for
// anything else.
internal static class DeletionPartitions
{
    public const string Other = "other";

    private static readonly HashSet<string> Kinds = new(StringComparer.Ordinal)
    {
        "rst",
        "sbt",
        "template",
        "schema",
        "meta",
        "kv",
        "audit",
        "usage",
        "transfer",
        "access",
        "federation",
    };

    // The kind of a partition of the given project.
    public static string KindOf(string partitionKey, string project)
    {
        var prefix = $"{project}.";

        if (!partitionKey.StartsWith(prefix, StringComparison.Ordinal))
        {
            return Other;
        }

        var rest = partitionKey[prefix.Length..];
        var end = rest.IndexOf('.', StringComparison.Ordinal);
        var kind = end < 0 ? rest : rest[..end];
        return Kinds.Contains(kind) ? kind : Other;
    }

    // The kind of a partition of an organization with the given projects: the longest project whose prefix it has (a
    // legacy dotted name "web.v2" before "web"), else the first segment as the project.
    public static string KindOf(string partitionKey, IEnumerable<string> projects)
    {
        var project = projects
            .Where(name => partitionKey.StartsWith($"{name}.", StringComparison.Ordinal))
            .OrderByDescending(name => name.Length)
            .FirstOrDefault();

        if (project is not null)
        {
            return KindOf(partitionKey, project);
        }

        var separator = partitionKey.IndexOf('.', StringComparison.Ordinal);
        return separator < 0 ? Other : KindOf(partitionKey, partitionKey[..separator]);
    }
}
