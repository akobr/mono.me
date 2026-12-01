namespace _42.Platform.Exhibition.Director.Staging;

// The answer of GET /api/stage. Live is true from the start of a run until a minute after it ended: the applications
// read at their fast pace while it is. Recent holds the last runs, the newest first.
public sealed record StageView(StageState State, bool Live, RunView? Run, IReadOnlyList<RunView> Recent, DateTimeOffset Now);
