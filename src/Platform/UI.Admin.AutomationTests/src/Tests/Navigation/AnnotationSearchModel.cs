namespace _42.Platform.UI.Admin.AutomationTests.Tests.Navigation;

// The model of NavigationCommandPaletteTests.CommandPalette_EditorActions_FindAndRecallAnnotation in
// NavigationCommandPaletteTests.json, and of the three tests of NavigationDetailPanelTests in
// NavigationDetailPanelTests.json: the annotation the test creates, and the text it types to find it, in the command
// palette or in "Filter annotations".
public sealed record AnnotationSearchModel(string Annotation, string Search);
