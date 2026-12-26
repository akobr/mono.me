using System;
using System.Collections.Generic;

namespace _42.Monorepo.Cli.Triggers.Configuration;

public sealed record ItemConfiguration(string Path, string JsonPath)
{
    public string? Type { get; init; }

    public IReadOnlyList<string> Dependencies { get; init; } = [];

    public IReadOnlySet<string> Scripts { get; init; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyDictionary<string, EventDeclaration> Events { get; init; } = new Dictionary<string, EventDeclaration>();
}
