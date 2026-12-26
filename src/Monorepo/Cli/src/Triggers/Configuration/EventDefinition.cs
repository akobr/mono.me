using System.Collections.Generic;

namespace _42.Monorepo.Cli.Triggers.Configuration;

/// <summary>
/// An event of <c>triggers.events</c>.
/// </summary>
public sealed record EventDefinition(string Name, int Stage, IReadOnlyList<TriggerCondition> Conditions);
