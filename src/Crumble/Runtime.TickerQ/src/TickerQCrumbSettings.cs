using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace _42.Crumble;

/// <summary>How crumbs run as jobs of TickerQ.</summary>
public sealed class TickerQCrumbSettings
{
    /// <summary>
    /// How many starts of one crumb run at the same time under one context key. The others wait in their order. The default is
    /// the number of processors, as on Orleans. So many files or due times at once do not take all threads of the process. The
    /// calls that a caller waits for have no limit.
    /// </summary>
    public int MaxRunningStarts { get; set; } = Environment.ProcessorCount;

    /// <summary>
    /// How an input and an output become JSON on their way between a crumb and its caller. The options are configured to lose
    /// nothing, so add to them, for example a converter.
    /// </summary>
    public JsonSerializerOptions SerializerOptions { get; } = new()
    {
        // without them a tuple is an empty object
        IncludeFields = true,

        // a number that is not one, such as an average of nothing, is a value too
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,

        // set, not left out, so that an application can put the resolver of its JsonSerializerContext before it
        TypeInfoResolver = new DefaultJsonTypeInfoResolver(),
    };
}
