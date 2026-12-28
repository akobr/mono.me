namespace _42.Platform.UI.Admin.AutomationTests.Tests.Annotations;

// The model of AnnotationFilterTests.AnnotationFilter_PhoneSheet_BuildsTheQuery in AnnotationFilterTests.json: the toggles
// that the test presses in the phone's filter sheet, in this order, and the one of them whose term it then removes. The
// terms that they write are what the test expects, so they stand in its code (AnnotationFilterTests.ToggleTerms).
public sealed record FilterSheetModel(string[] Toggles, string Removed);
