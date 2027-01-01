using Microsoft.CodeAnalysis;

namespace _42.Crumble.SourceGenerator.UnitTests;

internal sealed record GeneratorRunOptions
{
    public bool UsePreCompilationPhase { get; init; } = true;

    public bool IncludeSourcesAsAdditionalFiles { get; init; } = true;

    /// <summary>The name of the targets file that is passed instead of the sources, as for the code analysis of Rider.</summary>
    public string? ReadsCompilationBy { get; init; }

    /// <summary>Leaves out the Orleans generator, for names that it does not escape in its own output.</summary>
    public bool IncludeOrleans { get; init; } = true;

    public IEnumerable<string> PreprocessorSymbols { get; init; } = [];

    public string AssemblyName { get; init; } = "Crumbs";

    public IEnumerable<MetadataReference> Libraries { get; init; } = [];

    /// <summary>A source file that another generator writes, as the one of Razor does.</summary>
    public string? OtherGeneratorSource { get; init; }

    public string OtherGeneratorHintName { get; init; } = "Other.g.cs";
}
