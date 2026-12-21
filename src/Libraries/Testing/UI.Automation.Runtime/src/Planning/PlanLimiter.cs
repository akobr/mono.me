namespace _42.Testing.UI.Automation.Runtime.Planning;

// A parallel limiter: at most Limit tests of the limiter run at once. Name: the full name of the limiter's type.
public sealed record PlanLimiter(string Name, int Limit);
