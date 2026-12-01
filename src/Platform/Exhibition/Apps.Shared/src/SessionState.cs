namespace _42.Platform.Exhibition.Apps.Shared;

// The state of one visitor in one tenant, and when the visitor's first action there started it.
public sealed record SessionState<TState>(TState State, DateTimeOffset StartedAt)
    where TState : class;
