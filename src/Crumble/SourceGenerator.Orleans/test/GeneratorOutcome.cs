using System.Collections.Immutable;
using Microsoft.CodeAnalysis;

namespace _42.Crumble.SourceGenerator.UnitTests;

internal sealed class GeneratorOutcome(GeneratorDriverRunResult result, Compilation output, ImmutableArray<Diagnostic> generatorDiagnostics)
{
    public IReadOnlyList<GeneratedSourceResult> CrumbleSources => result.Results[0].GeneratedSources;

    public IReadOnlyList<GeneratedSourceResult> OrleansSources => result.Results[1].GeneratedSources;

    public Exception? CrumbleException => result.Results[0].Exception;

    public IReadOnlyList<Diagnostic> GeneratorDiagnostics => generatorDiagnostics;

    /// <summary>Everything that fails the build: from generators and from compiling the code with what they generated.</summary>
    public IReadOnlyList<Diagnostic> Errors => generatorDiagnostics
        .Concat(output.GetDiagnostics())
        .Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
        .ToArray();

    /// <summary>Warnings the compiler reports in the code the Crumble generator wrote.</summary>
    public IReadOnlyList<Diagnostic> WarningsInGeneratedCrumbs => output.GetDiagnostics()
        .Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Warning
                                    && diagnostic.Location.SourceTree?.FilePath.Contains("GrainSourceGenerator", StringComparison.Ordinal) == true)
        .ToArray();

    public IEnumerable<string> ProxyNames => OrleansSources
        .Select(static source => source.HintName)
        .Where(static name => name.Contains(".orleans.proxy.", StringComparison.Ordinal));

    public IEnumerable<string> GeneratorDiagnosticIds => generatorDiagnostics.Select(static diagnostic => diagnostic.Id);

    public string CrumbleText(string hintNamePart)
    {
        return string.Join("\n", CrumbleSources
            .Where(source => source.HintName.Contains(hintNamePart, StringComparison.Ordinal))
            .Select(static source => source.SourceText.ToString()));
    }
}
