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
    public int TitleLength { get; } = ModelValue.Require(TitleLength, TitleLength == 200, "must be 200, the limit");

    public int TooLongTitleLength { get; } = ModelValue.Require(
        TooLongTitleLength,
        TooLongTitleLength == 201,
        "must be 201, one over the limit of 200");

    public int DescriptionLength { get; } = ModelValue.Require(
        DescriptionLength,
        DescriptionLength is >= 1 and <= 9000,
        "must be 1 to 9000, because the form shows the character count above it");

    public int TooLongDescriptionLength { get; } = ModelValue.Require(
        TooLongDescriptionLength,
        TooLongDescriptionLength == 10_001,
        "must be 10001, one over the limit of 10000");
}
