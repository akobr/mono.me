namespace _42.Platform.Storyteller.Deleting;

// The texts a purge stores on its job (LastError) and in its access audit record.
public static class DeletionErrors
{
    // The longest LastError a job keeps.
    public const int MaxLastErrorLength = 500;

    public const string PreviousRunDidNotFinish = "The previous run did not finish.";

    public const string PurgedAfterWindow = "purged after the restore window";

    public const string PurgedAtOnce = "purged at once";

    // The failure of an attempt as a job keeps it, on one line and at most MaxLastErrorLength characters long. The target's
    // Owners (a view's Administrators) read it, so only the platform's own exceptions, whose messages are written for a
    // caller, keep their message. Those of a service (Cosmos DB, the vault, the storage, an identity provider) name
    // resources and identities of the deployment: they become the stage and, when known, the HTTP status, and the operator
    // finds the exception in the log.
    public static string Describe(DeletionStage stage, Exception exception, int? status = null)
    {
        ArgumentNullException.ThrowIfNull(exception);

        return exception is StorytellerException
            ? Truncate(exception.Message)
            : $"{StepOf(stage)} failed{(status is { } code ? $" (HTTP {code})" : string.Empty)}.";
    }

    public static string Truncate(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var line = text.ReplaceLineEndings(" ").Trim();
        return line.Length <= MaxLastErrorLength ? line : string.Concat(line.AsSpan(0, MaxLastErrorLength - 3), "...");
    }

    private static string StepOf(DeletionStage stage) => stage switch
    {
        DeletionStage.Machines => "Deleting the machines",
        DeletionStage.Credentials => "Deleting the shared certificates and the trusted issuers",
        DeletionStage.Data or DeletionStage.Sweep => "Deleting the data",
        DeletionStage.Keys => "Deleting the encryption keys",
        DeletionStage.Archives => "Deleting the export and import archives",
        DeletionStage.Invitations => "Deleting the invitations",
        DeletionStage.Accounts => "Removing the target from the accounts",
        _ => "Finishing the purge",
    };

    // The Detail of a …Purged record: after the restore window, or at once when "Delete now" asked for it before the
    // window closed.
    public static string PurgeDetail(DateTimeOffset? purgeRequestedAt, DateTimeOffset purgeAfter)
    {
        return purgeRequestedAt is { } requested && requested < purgeAfter ? PurgedAtOnce : PurgedAfterWindow;
    }

    // The note of an organization bound to a dedicated Managed HSM: its name stays reserved until an operator removes the
    // binding, so a new organization of the name never uses the previous customer's HSM.
    public static string ManagedHsmBindingNote(string organization)
    {
        return $"The organization '{organization}' is bound to a dedicated Managed HSM (KeyValues:Protection:OrganizationManagedHsms:{organization}); its name stays reserved until an operator removes the binding.";
    }
}
