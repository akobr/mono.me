using System.Collections.Generic;

namespace _42.Monorepo.Cli.Triggers.Configuration;

public sealed record TypeConfiguration(string Key, string JsonPath)
{
    public IReadOnlyDictionary<string, string> Scripts { get; init; } = new Dictionary<string, string>();

    public IReadOnlyDictionary<string, EventDeclaration> Events { get; init; } = new Dictionary<string, EventDeclaration>();
}
