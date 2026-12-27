using _42.Platform.Storyteller.DbCreator.DataSets;

namespace _42.Platform.Storyteller.DbCreator;

public static class ExitCodes
{
    public const int SUCCESS = 0;

    // input errors negative
    public const int ERROR_INPUT_PARSING = -1;

    // errors 1 - 39
    public const int ERROR_CRASH = 1;

    // wrong input: an unknown set, an invalid manifest, annotations.jsonl, key-values.json or project-settings.json, a
    // level a seed cannot write (Hsm, Byok, Hyok, or Standard without a vault), sets of one run with different project
    // settings, a set beyond the limits, a cycle, a bad name, a missing project in an organization whose Owner is not
    // the owner, a deleted organization, project or view (restorable, or purged with its name not free yet; also in a
    // dry run), an invalid account id (DataSetException); a type, an organization or an account that the command
    // organization type refuses (StorytellerException)
    public const int ERROR_WRONG_INPUT = 2;

    // the database does not have the layout of the shared container organizations, see DatabaseLayoutException
    public const int ERROR_DATABASE_LAYOUT = 3;

    // a document, an annotation, a pair or the project settings of a data set failed, or a set was not seeded because a
    // set it depends on failed
    public const int ERROR_SEED_FAILED = 4;

    // warnings from 40
    public const int WARNING_ABORTED = 40;
    public const int WARNING_NO_WORK_NEEDED = 42;
    public const int WARNING_INTERACTION_NEEDED = 43;
    public const int WARNING_UNAUTHORIZED_ACCESS = 44;

    // The code of a seed that ran: failures decide it, warnings never do, and a set seeded already is a success.
    public static int Of(DataSetRunResult run)
    {
        return run.HasFailures ? ERROR_SEED_FAILED : SUCCESS;
    }
}
