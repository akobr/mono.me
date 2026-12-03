namespace _42.Testing.UI.Automation.Runtime.Recording.Terminal;

// What a rendering gave: when on the video the composition's clock started (its offset), and how long the video is.
public sealed record TerminalRendering(double OffsetMs, double DurationMs);
