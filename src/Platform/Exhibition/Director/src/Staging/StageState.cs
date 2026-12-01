namespace _42.Platform.Exhibition.Director.Staging;

// The stage as a start of a run sees it.
public enum StageState
{
    // The Director is putting the whole catalog back, at its start and once more a little later. No run starts.
    Preparing,

    // A run can start.
    Free,

    // A run is on stage, from its start until everything is put back.
    Busy,
}
