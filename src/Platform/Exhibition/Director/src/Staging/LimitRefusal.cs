namespace _42.Platform.Exhibition.Director.Staging;

// A start that a limit refuses: the code of the limit and how long until a start can pass it.
internal sealed record LimitRefusal(string Code, TimeSpan RetryAfter);
