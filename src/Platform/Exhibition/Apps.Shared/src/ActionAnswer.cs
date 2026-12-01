using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace _42.Platform.Exhibition.Apps.Shared;

// The answer of an action: Done with its result, or Refused with the reason. Both carry the visitor's state in the
// tenant after the action. A refusal is no error: the configuration said no.
internal sealed record ActionAnswer(
    ActionAnswer.Kind Outcome,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] JsonNode? Result,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Reason,
    JsonObject State,
    DateTimeOffset Now)
{
    internal enum Kind
    {
        Done,
        Refused,
    }
}
