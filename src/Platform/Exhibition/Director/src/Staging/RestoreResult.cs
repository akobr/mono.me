namespace _42.Platform.Exhibition.Director.Staging;

internal sealed record RestoreResult(RestoreStatus Status, RunView? Run = null);
