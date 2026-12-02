namespace _42.Testing.UI.Automation.Runtime.Recording;

// The calls of a trace in the order they started, and the trace's clock (context-options: wallTime in milliseconds
// since the epoch at monotonicTime).
public sealed record TraceLog(IReadOnlyList<TraceCall> Calls, double? WallTime, double? MonotonicTime)
{
    // The trace time of a call's end, e.g. of Page.screencastStart: the video's first frame.
    public TraceCall? FirstCall(string method)
    {
        return Calls.FirstOrDefault(call => string.Equals(call.Method, method, StringComparison.Ordinal));
    }
}
