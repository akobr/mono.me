namespace _42.Testing.UI.Automation.Runtime.Recording.Terminal;

// A recorded terminal on the recording's clock (milliseconds from its start): the asciicast events, when each step
// started (in the order of the steps), the runs and verifications, and how long it lasts.
public sealed record TerminalComposition(IReadOnlyList<CastEvent> Cast, IReadOnlyList<double> StepStarts, IReadOnlyList<ComposedEvent> Events, double DurationMs);
