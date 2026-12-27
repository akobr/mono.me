namespace _42.Crumble;

/// <summary>What the journal did with the input or the output of a run.</summary>
public enum CrumbPayloadState
{
    /// <summary>There was none: the crumb has no input or output, the value was <see langword="null"/>, or the run has not completed.</summary>
    None = 0,

    /// <summary>There was one, but the journal does not store them, see <see cref="TableJournalSettings.IsFullStoreEnabled"/>.</summary>
    NotEnabled,

    /// <summary>It was stored.</summary>
    Stored,

    /// <summary>It is larger than <see cref="TableJournalSettings.MaxPayloadSize"/>, and nothing of it is stored.</summary>
    TooLarge,

    /// <summary>It cannot become JSON. The log has the reason.</summary>
    NotSerializable,

    /// <summary>
    /// The storage refused it, or did not confirm it in time. The log has the error. When the Azure SDK was repeating a request
    /// that failed, this is only a timeout, and the log of the SDK has the reason. In rare cases the payload is there all the
    /// same, when only the answer of the storage was late.
    /// </summary>
    Failed,
}

/// <summary>The input or the output of a run, as the record of the run has it.</summary>
/// <param name="State">What the journal did with it.</param>
/// <param name="Type">The name of its .NET type, for a person who reads the record.</param>
/// <param name="Size">The bytes of its JSON, when the journal has made it.</param>
public record CrumbPayload(CrumbPayloadState State, string? Type = null, long? Size = null)
{
    public static readonly CrumbPayload None = new(CrumbPayloadState.None);
}
