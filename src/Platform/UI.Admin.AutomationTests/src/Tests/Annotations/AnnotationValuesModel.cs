using System.Text.Json.Nodes;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Annotations;

// The model of AnnotationFormTests.AnnotationForm_Values_TypedRowsAndDuplicates in AnnotationFormTests.json: the Values that
// the test adds to the subject row by row, a text first and a number second, whose key a third row repeats, and the filter
// of the subject with values.
public sealed record AnnotationValuesModel(string Key, JsonObject Values, string Filter)
{
    public string Filter { get; } = ModelValue.Require(Filter, Filter.EndsWith(" has:values", StringComparison.Ordinal), "must end with has:values");
}
