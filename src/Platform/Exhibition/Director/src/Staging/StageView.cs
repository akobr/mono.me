namespace _42.Platform.Exhibition.Director.Staging;

// The answer of GET /api/stage. Live is true while the stage is Busy or Preparing, and until a minute after a run or a
// preparation ended: the applications read at their fast pace while it is. Recent holds the last runs, the newest
// first.
public sealed record StageView(StageState State, bool Live, RunView? Run, IReadOnlyList<RunView> Recent, DateTimeOffset Now);
