using System.Collections.Generic;

namespace _42.Monorepo.Cli.Triggers.Configuration;

/// <summary>
/// An event in <c>events</c> of an item or a type.
/// </summary>
/// <param name="Event">The name of the event.</param>
/// <param name="JsonPath">The place in <c>mrepo.json</c>, for messages.</param>
public sealed record EventDeclaration(string Event, string JsonPath)
{
    public const string DEFAULT_RUNNER = "ubuntu-latest";
    public const string DOTNET = "dotnet";
    public const string NODE = "node";

    /// <summary>
    /// Gets a value indicating whether the declaration is <c>false</c>: it turns off the event of the type.
    /// </summary>
    public bool IsOff { get; init; }

    public string Script { get; init; } = Event;

    /// <summary>
    /// Gets the conditions that replace the ones of the event; null when they do not.
    /// </summary>
    public IReadOnlyList<TriggerCondition>? Conditions { get; init; }

    public string? Environment { get; init; }

    public IReadOnlyList<string> Secrets { get; init; } = [];

    public string Runner { get; init; } = DEFAULT_RUNNER;

    public IReadOnlyList<string> Requires { get; init; } = [DOTNET];
}
