namespace _42.Platform.UI.Admin.AutomationTests.Tests.Settings;

// The model of SettingsPreferencesTests.Preferences_ChangeAndReset_RestoresDefaults in SettingsPreferencesTests.json: what
// the test picks in Preferences, each another value than the default of a fresh browser: the tabs of Row density, Document
// format and Annotation editing, the date format by its pattern, and the personal name of an annotation type by its code.
public sealed record PreferencesModel(
    string RowDensity,
    string DocumentFormat,
    string AnnotationEditing,
    string DateFormat,
    string TypeCode,
    string TypeName)
{
    public string RowDensity { get; } = ModelValue.Require(RowDensity, RowDensity != "Compact", "must not be Compact, the default");

    public string DocumentFormat { get; } = ModelValue.Require(DocumentFormat, DocumentFormat != "JSON", "must not be JSON, the default");

    public string AnnotationEditing { get; } = ModelValue.Require(AnnotationEditing, AnnotationEditing != "Form", "must not be Form, the default");
}
