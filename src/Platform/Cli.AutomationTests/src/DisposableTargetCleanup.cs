using _42.Platform.Cli.AutomationTests.Running;

namespace _42.Platform.Cli.AutomationTests;

// What the cleanup of a disposable project or organization does next (CliTest.DeleteDisposableTargetAtCleanup), decided
// by the exit code and the output of sform alone, so the self tests check it without a target.
internal enum CleanupStep
{
    // Deleted with its purge asked for, purged, or gone already.
    Done,

    // The delete found it deleted or purged by the case: account points purge <key> -y finishes it.
    Purge,

    // The API asks for a newer sign-in (StepUpRequired): logged and left to the maintenance purge.
    LeaveToMaintenance,

    // Any other refusal: the cleanup fails the attempt.
    Fail,
}

internal static class DisposableTargetCleanup
{
    // After sform account points delete <key> -y --purge-now.
    public static CleanupStep AfterDelete(SformResult delete, string key)
    {
        ArgumentNullException.ThrowIfNull(delete);
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        if (delete.Succeeded || IsGone(delete))
        {
            return CleanupStep.Done;
        }

        if (IsStepUpRequired(delete))
        {
            return CleanupStep.LeaveToMaintenance;
        }

        // The case left the target deleted: the preview answers 404 OrganizationDeleted or ProjectDeleted. Or the case
        // purged an organization: its purge took the Owner's membership with it, so the preview answers 403 AccessDenied
        // (a purged project of Target:Organization answers "doesn't exist", as its Owner still owns the organization).
        // account points purge reads the deletion first, which its deleter may always read: it asks for the purge, or ends
        // with 42 for a target purged already.
        var deletedCode = key.Contains('.', StringComparison.Ordinal) ? "ProjectDeleted" : "OrganizationDeleted";
        return HasErrorCode(delete, deletedCode) || (delete.ExitCode == (int)CliExit.Unauthorized && HasErrorCode(delete, "AccessDenied"))
            ? CleanupStep.Purge
            : CleanupStep.Fail;
    }

    // After sform account points purge <key> -y: a purge requested already or done answers 0 or 42.
    public static CleanupStep AfterPurge(SformResult purge)
    {
        ArgumentNullException.ThrowIfNull(purge);

        if (purge.ExitCode is (int)CliExit.Success or (int)CliExit.NoWorkNeeded || IsGone(purge))
        {
            return CleanupStep.Done;
        }

        return IsStepUpRequired(purge) ? CleanupStep.LeaveToMaintenance : CleanupStep.Fail;
    }

    // Whether sform ended because the API asks for a newer sign-in (44 and the error code StepUpRequired): a delete, a
    // restore or a purge after the step-up window of the user's sign-in.
    public static bool IsStepUpRequired(SformResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        return result.ExitCode == (int)CliExit.Unauthorized && Says(result, "StepUpRequired");
    }

    // The target does not exist (any more): 2 and the API's "The project '…' doesn't exist.".
    private static bool IsGone(SformResult result)
    {
        return result.ExitCode == (int)CliExit.WrongInput && result.PlainStdOut.Contains("doesn't exist", StringComparison.Ordinal);
    }

    private static bool HasErrorCode(SformResult result, string errorCode)
    {
        return Says(result, $"Error code: {errorCode}");
    }

    private static bool Says(SformResult result, string text)
    {
        return result.PlainStdOut.Contains(text, StringComparison.Ordinal) || result.PlainStdErr.Contains(text, StringComparison.Ordinal);
    }
}
