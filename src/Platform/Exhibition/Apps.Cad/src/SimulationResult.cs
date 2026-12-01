using System.Text.Json.Serialization;

namespace _42.Platform.Exhibition.Apps.Cad;

// What happened to a part that was dropped off the ledge. Suspended: the worker held it, for HangTimeMs (0 for a
// part it did not hold). Falls: gravity took it afterwards, within FallMs; a part that does not fall drifts off, and
// has no FallMs, also in the visitor's state, which writes a null otherwise. The verdict says it in words.
public sealed record SimulationResult(
    string Part,
    string Kind,
    int WeightKg,
    bool Suspended,
    int HangTimeMs,
    bool Falls,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? FallMs,
    Drawing Drawing,
    string Verdict);
