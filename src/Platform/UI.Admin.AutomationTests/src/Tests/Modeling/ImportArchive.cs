namespace _42.Platform.UI.Admin.AutomationTests.Tests.Modeling;

// A zip that a test imports, in the model of the test: its file name, its annotations with their documents and, when
// given, its other files, in this order.
public sealed record ImportArchive(string FileName, ArchivedAnnotation[] Annotations, ArchivedFile[]? Files = null);
