using System;
using System.Collections.Generic;

namespace _42.Monorepo.Cli.Triggers;

/// <summary>
/// The plan cannot be created for a reason the user can do something about. The messages are shown as they are.
/// </summary>
public sealed class TriggerException : Exception
{
    public TriggerException(string message)
        : this([message])
    {
        // no operation
    }

    public TriggerException(IReadOnlyList<string> messages)
        : base(string.Join(Environment.NewLine, messages))
    {
        Messages = messages;
    }

    public IReadOnlyList<string> Messages { get; }
}
