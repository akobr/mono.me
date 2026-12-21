namespace _42.Crumble.SourceGenerator.Model;

/// <summary>The crumbs of one source file, with what is needed to resolve their types in a generated file.</summary>
/// <remarks>The models hold only strings and equatable values, never symbols or syntax, so the pipeline can cache them and they do not keep a compilation alive.</remarks>
internal sealed record CrumbFileModel(
    string HintName,
    string Usings,
    EquatableArray<CrumbClassModel> Classes);
