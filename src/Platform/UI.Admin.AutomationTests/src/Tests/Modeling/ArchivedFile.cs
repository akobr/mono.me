namespace _42.Platform.UI.Admin.AutomationTests.Tests.Modeling;

// A file in the model of an import with its exact text, one that is no document of the view: its path in the archive
// (its name, when it is chosen itself) and its text.
public sealed record ArchivedFile(string Path, string Text);
