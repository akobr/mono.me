namespace _42.Platform.UI.Admin.AutomationTests.Tests.Modeling;

// A change that a test makes to the document in an editor, in the model of the test: the first From becomes To, both as
// the editor shows them, a JSON string with its quotes.
public sealed record TextChange(string From, string To);
