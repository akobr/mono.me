namespace _42.Platform.UI.Admin.AutomationTests.Tests.Annotations;

// The model of AnnotationFormTests.AnnotationForm_TitleAndMarkdown_SaveAndPreviewSafely in AnnotationFormTests.json: the
// subject, its title and its Markdown description, with a heading, a list, raw HTML, a javascript: link and an https link.
// The checks of the preview name these parts as the product renders them, so another text needs other checks.
public sealed record AnnotationTextsModel(string Key, string Title, string Description)
{
    public string Description { get; } = ModelValue.Require(
        Description,
        Description.Contains("[x](javascript:", StringComparison.Ordinal),
        "must have a javascript: link with the text x, which the preview must not show as a link");
}
