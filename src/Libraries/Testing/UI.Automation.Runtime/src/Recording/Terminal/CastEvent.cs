namespace _42.Testing.UI.Automation.Runtime.Recording.Terminal;

// An event of an asciicast v2 file at Ms milliseconds from its start: "o" output, "m" a marker (a step).
public sealed record CastEvent(double Ms, string Kind, string Data);
