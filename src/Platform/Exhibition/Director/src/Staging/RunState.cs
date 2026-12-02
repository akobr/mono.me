namespace _42.Platform.Exhibition.Director.Staging;

// Applying, then Applied for the hold, then Restoring and Restored. Failed when a step or a restore went wrong.
public enum RunState
{
    Applying,
    Applied,
    Restoring,
    Restored,
    Failed,
}
