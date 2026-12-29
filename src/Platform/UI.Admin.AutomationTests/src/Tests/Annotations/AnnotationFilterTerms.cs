namespace _42.Platform.UI.Admin.AutomationTests.Tests.Annotations;

// The filter terms of an AnnotationQualifiersModel, each named after what it asks for: Key is a glob of the subject's
// executions, Ancestor a usage, Text the free text of the second context. The test types each alone, except Executions and
// NotExecutionsOrContexts, which it types behind Subject.
public sealed record AnnotationFilterTerms(
    string Subject,
    string Executions,
    string NotExecutionsOrContexts,
    string Key,
    string Ancestor,
    string Responsibility,
    string Context,
    string Unit,
    string Text)
{
    public string Key { get; } = ModelValue.Require(
        Key,
        Key.StartsWith("key:", StringComparison.Ordinal) && Key.Contains('*', StringComparison.Ordinal),
        "must be a glob of a key");

    // As free text each of the three lists the same rows, so only the qualifier makes it the case's filter.
    public string Responsibility { get; } = ModelValue.Require(Responsibility, Responsibility.StartsWith("responsibility:", StringComparison.Ordinal), "must be a term responsibility:…");

    public string Context { get; } = ModelValue.Require(Context, Context.StartsWith("context:", StringComparison.Ordinal), "must be a term context:…");

    public string Unit { get; } = ModelValue.Require(Unit, Unit.StartsWith("unit:", StringComparison.Ordinal), "must be a term unit:…");

    public string Text { get; } = ModelValue.Require(Text, !Text.Contains(':', StringComparison.Ordinal), "must be free text, without a qualifier");
}
