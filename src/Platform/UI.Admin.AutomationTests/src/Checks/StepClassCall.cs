namespace _42.Platform.UI.Admin.AutomationTests.Checks;

// A step class that narrates (StepClassCheck), at its line of the file: File is the path from the repository, Class the
// step class (with its containing types, "Outer.InnerSteps"), Method the name it calls, Step or StepAsync.
public sealed record StepClassCall(string File, int Line, string Class, string Method);
