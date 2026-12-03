namespace _42.Testing.UI.Automation.Runtime.Recording;

// Title and Url: the case's title and the link of its page, when its system gives them (ITestCaseStepSource.GetCaseAsync).
public sealed record TimelineCase(string? System, string Id, string? Title = null, string? Url = null);
