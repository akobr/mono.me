namespace _42.Platform.UI.Admin.AutomationTests.Narration;

// A Step(…) call of a test: the case step it starts (null for Step("title")), its title and its line. Unresolved: a
// numbered call whose number the source does not give as a literal or a constant of the method or class.
public sealed record NarratedStep(int? Number, string Title, int Line, bool Unresolved = false);
