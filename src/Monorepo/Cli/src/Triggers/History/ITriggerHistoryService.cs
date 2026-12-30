using System;
using System.Threading;

namespace _42.Monorepo.Cli.Triggers.History;

/// <summary>
/// Plans past commits again, with the same planner. It only reads the git repository of the current folder.
/// </summary>
public interface ITriggerHistoryService
{
    /// <exception cref="TriggerException">The range is not valid, or the repository cannot be read.</exception>
    /// <exception cref="OperationCanceledException">Somebody stopped it before the last commit.</exception>
    TriggerHistory Replay(HistoryRequest request, CancellationToken cancellationToken = default);
}
