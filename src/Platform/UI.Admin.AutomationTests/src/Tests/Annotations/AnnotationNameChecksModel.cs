namespace _42.Platform.UI.Admin.AutomationTests.Tests.Annotations;

// The model of AnnotationCreateTests.NewAnnotation_InvalidOrExistingKey_DisablesCreate in AnnotationCreateTests.json: a
// subject that exists before, a name with a dot, which is refused, a new context of the subject, which the test enters and
// never creates, and the filter of the subject's contexts.
public sealed record AnnotationNameChecksModel(string Existing, string DottedName, string Context, string Filter)
{
    public string Filter { get; } = ModelValue.Require(
        Filter,
        $"key:{Context}".StartsWith(Filter, StringComparison.Ordinal),
        "must match the context, or it would find nothing for another reason");
}
