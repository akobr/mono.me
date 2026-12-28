namespace _42.Platform.UI.Admin.AutomationTests.Tests.Modeling;

// A subject that a test creates and deletes, by its key, in the model of the test; with a context, the test creates the
// context, which creates the subject, and the deletion of the subject deletes the context with it.
public sealed record DeletedSubject(string Key, string? Context = null);
