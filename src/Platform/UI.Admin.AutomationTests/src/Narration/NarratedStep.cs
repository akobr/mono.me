namespace _42.Platform.UI.Admin.AutomationTests.Narration;

// A Step(…) call of a test: the case step it starts (null for Step("title")), its title and its line.
public sealed record NarratedStep(int? Number, string Title, int Line);
