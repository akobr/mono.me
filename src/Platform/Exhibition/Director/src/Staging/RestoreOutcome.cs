namespace _42.Platform.Exhibition.Director.Staging;

// How the restore of a scenario ended.
internal enum RestoreOutcome
{
    // Every step that has a restore is put back.
    Done,

    // The platform turned a restore down for good. The other steps were still put back.
    Rejected,

    // The machine may not write. The rest was not sent.
    Denied,

    // The platform did not answer, and the restore was not asked to keep trying.
    Unanswered,
}
