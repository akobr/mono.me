using System;
using System.Collections.Generic;

namespace _42.Monorepo.Cli.Triggers.Configuration;

public sealed record ItemConfiguration(string Path, string JsonPath)
{
    public string? Type { get; init; }

    public IReadOnlyList<string> Dependencies { get; init; } = [];

    /// <summary>
    /// Gets the scripts by their names. An empty one hides the script that the item would get from above.
    /// </summary>
    public IReadOnlyDictionary<string, string> Scripts { get; init; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyDictionary<string, EventDeclaration> Events { get; init; } = new Dictionary<string, EventDeclaration>();
}
