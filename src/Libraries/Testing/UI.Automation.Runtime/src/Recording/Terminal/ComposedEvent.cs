namespace _42.Testing.UI.Automation.Runtime.Recording.Terminal;

// An action (a run) or verification of the composed recording, with the index of the step it belongs to (null before
// the first step).
public sealed record ComposedEvent(int? Step, TimelineEvent Event);
