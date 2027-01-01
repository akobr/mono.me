using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace _42.Crumble;

/// <summary>What the job of a crumb carries: the context of its caller and the input.</summary>
internal sealed record CrumbJobRequest
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
        DictionaryKeyPolicy = null,
        Converters = { new ScalarConverter() },
    };

    /// <summary>The host whose call made the job.</summary>
    public required Guid HostId { get; init; }

    public required string ContextKey { get; init; }

    public required HashSet<string> Flags { get; init; }

    public required Dictionary<string, object> Properties { get; init; }

    public JsonElement? Input { get; init; }

    public string? TraceParent { get; init; }

    public string? TraceState { get; init; }

    /// <summary>
    /// The span of the caller. It counts as a remote one, so that a trace that is not recorded stays so in the crumb, instead of
    /// a new one that begins there.
    /// </summary>
    [JsonIgnore]
    public ActivityContext Trace => ActivityContext.TryParse(TraceParent, TraceState, isRemote: true, out var context) ? context : default;

    /// <exception cref="NotSupportedException">A property of the context has a value that the job cannot carry.</exception>
    public byte[] ToBytes() => JsonSerializer.SerializeToUtf8Bytes(this, Options);

    public static CrumbJobRequest FromBytes(ReadOnlySpan<byte> bytes)
    {
        return JsonSerializer.Deserialize<CrumbJobRequest>(bytes, Options) ?? throw new JsonException("The request of the job is empty.");
    }
}
