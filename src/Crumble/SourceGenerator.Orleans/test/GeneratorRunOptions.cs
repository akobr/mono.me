namespace _42.Crumble.SourceGenerator.UnitTests;

internal sealed record GeneratorRunOptions
{
    public bool UsePreCompilationPhase { get; init; } = true;

    public bool IncludeSourcesAsAdditionalFiles { get; init; } = true;

    /// <summary>Passes the marker of the targets file instead of the sources, as for the code analysis of Rider.</summary>
    public bool ReadsCompilation { get; init; }

    public IEnumerable<string> PreprocessorSymbols { get; init; } = [];
}
