namespace _42.Platform.UI.Admin.AutomationTests.Tests.Annotations;

// The model of AnnotationFormTests.AnnotationForm_FieldLimits_BlockSave in AnnotationFormTests.json: the lengths of the
// titles and the descriptions that the test generates, in characters, each once within its limit (200 and 10,000) and once
// over it, and a relative and an absolute documentation link.
public sealed record AnnotationLimitsModel(
    string Key,
    int TitleLength,
    int TooLongTitleLength,
    int DescriptionLength,
    int TooLongDescriptionLength,
    string RelativeLink,
    string Link)
{
    public int TooLongTitleLength { get; } = ModelValue.Require(
        TooLongTitleLength,
        TooLongTitleLength == TitleLength + 1,
        "must be one more than titleLength, the limit");

    public int TooLongDescriptionLength { get; } = ModelValue.Require(
        TooLongDescriptionLength,
        TooLongDescriptionLength == 10_001,
        "must be 10001, one over the limit of 10000");
}
