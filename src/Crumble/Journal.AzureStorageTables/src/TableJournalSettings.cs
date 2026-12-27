using System.Text.Json;

namespace _42.Crumble;

/// <summary>What the journal stores of the runs of crumbs, next to their state, duration and event.</summary>
public class TableJournalSettings
{
    /// <summary>
    /// Whether the journal stores the inputs and outputs of all crumbs, each as a blob of JSON. This is the default. It stores
    /// everything that is in them, also personal data and secrets, so who can read the storage account can read these too.
    /// When it is <see langword="false"/>, the application needs no <c>BlobServiceClient</c>.
    /// </summary>
    public bool IsFullStoreEnabled { get; set; } = true;

    /// <summary>
    /// The largest input or output that is stored, in bytes of its JSON. Each is measured alone, and nothing is stored of a
    /// larger one. <see langword="null"/>, the default, is no limit of the size. The time is limited: an upload can take half
    /// of <see cref="JournalGuard.Timeout"/>.
    /// </summary>
    public long? MaxPayloadSize { get; set; }

    /// <summary>
    /// How an input and an output become JSON. The options are configured to lose as little as possible, so add to them,
    /// for example a converter. A host that reads what another one has written needs the same.
    /// </summary>
    public JsonSerializerOptions SerializerOptions { get; } = JournalJson.CreateOptions();
}
