namespace _42.Platform.Cli.AutomationTests.Tests.Schemas;

// The kinds of schema of sform story schema: the schema of an annotation type in a view (type), of one annotation
// (annotation), and of the annotations of a type below an ancestor (descendant). The JSON models write them in
// camelCase ("type", "annotation", "descendant").
public enum SchemaKind
{
    Type,
    Annotation,
    Descendant,
}
