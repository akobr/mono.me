using System.Collections.Generic;

namespace _42.Monorepo.Cli.Triggers.Planning;

public sealed record AffectedItem(string Path, IReadOnlyList<TriggerReason> Reasons);
