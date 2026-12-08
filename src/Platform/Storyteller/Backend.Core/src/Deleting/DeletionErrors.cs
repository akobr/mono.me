namespace _42.Platform.Storyteller.Deleting;

// The texts a purge stores on its job (LastError) and in its access audit record.
public static class DeletionErrors
{
    // The longest LastError a job keeps.
    public const int MaxLastErrorLength = 500;

    public const string PreviousRunDidNotFinish = "The previous run did not finish.";

    public const string PurgedAfterWindow = "purged after the restore window";

    public const string PurgedAtOnce = "purged at once";

    // The failure of an attempt as a job keeps it: the message of the exception (never a value of the target), on one
    // line and at most MaxLastErrorLength characters long.
    public static string Describe(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        var text = exception is StorytellerException
            ? exception.Message
            : $"{exception.GetType().Name}: {exception.Message}";
        return Truncate(text);
    }

    public static string Truncate(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var line = text.ReplaceLineEndings(" ").Trim();
        return line.Length <= MaxLastErrorLength ? line : string.Concat(line.AsSpan(0, MaxLastErrorLength - 3), "...");
    }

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
