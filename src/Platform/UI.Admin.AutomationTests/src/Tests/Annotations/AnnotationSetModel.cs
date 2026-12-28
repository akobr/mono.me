namespace _42.Platform.UI.Admin.AutomationTests.Tests.Annotations;

// Annotations whose keys share a prefix and end in -1, -2, …, in the order of their keys, and the filter of the prefix,
// which lists them and nothing else. The model of
// AnnotationCatalogTests.AnnotationCatalog_ReturnFromSection_RestoresPageMemory (two keys) and of
// AnnotationDetailTests.AnnotationDetail_Keyboard_MovesOpensAndCloses (three keys), each in the JSON file of its class.
public sealed record AnnotationSetModel(string[] Keys, string Filter);
