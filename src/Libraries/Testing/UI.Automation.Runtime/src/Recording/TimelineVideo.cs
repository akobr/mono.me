namespace _42.Testing.UI.Automation.Runtime.Recording;

// Size: the largest frame the recording asked for; the page keeps its aspect ratio inside it.
public sealed record TimelineVideo(string File, double DurationMs, TimelineSize Size);
