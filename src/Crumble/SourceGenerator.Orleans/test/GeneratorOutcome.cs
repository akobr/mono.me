using System.Collections.Immutable;
using System.Text;
using _42.Crumble.SourceGenerator.Flow;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace _42.Crumble.SourceGenerator.UnitTests;

internal sealed class GeneratorOutcome(GeneratorDriverRunResult result, Compilation output, ImmutableArray<Diagnostic> generatorDiagnostics)
{
    /// <summary>What the generator wrote for the sources, without the files that every project gets.</summary>
    public IReadOnlyList<GeneratedSourceResult> CrumbleSources => result.Results[0].GeneratedSources
        .Where(static source => source.HintName is not (FlowClientExtensions.HintName or "Microsoft.CodeAnalysis.EmbeddedAttribute.cs"))
        .ToArray();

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

    /// <summary>What the analyzer of the package reports in the finished compilation.</summary>
    public async Task<IReadOnlyList<Diagnostic>> AnalyzeAsync(CancellationToken token)
    {
        // a project that turns the rules off gets the same
        var options = output.Options.WithSpecificDiagnosticOptions(new FlowCallAnalyzer().SupportedDiagnostics
            .Select(static rule => KeyValuePair.Create(rule.Id, ReportDiagnostic.Suppress)));

        return await output.WithOptions(options).WithAnalyzers([new FlowCallAnalyzer()]).GetAnalyzerDiagnosticsAsync(token);
    }

    /// <summary>The same outcome after a change of the first source file, without another run of the generators.</summary>
    public GeneratorOutcome Edit(Func<string, string> change)
    {
        var file = output.SyntaxTrees.First(static tree => tree.FilePath.EndsWith("File0.cs", StringComparison.Ordinal));
        var edited = file.WithChangedText(SourceText.From(change(file.ToString()), Encoding.UTF8));

        return new GeneratorOutcome(result, output.ReplaceSyntaxTree(file, edited), generatorDiagnostics);
    }

    public byte[] Emit()
    {
        using var stream = new MemoryStream();
        var emitted = output.Emit(stream);

        return emitted.Success
            ? stream.ToArray()
            : throw new InvalidOperationException(string.Join("\n", emitted.Diagnostics.Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)));
    }

    public string CrumbleText(string hintNamePart)
    {
        return string.Join("\n", CrumbleSources
            .Where(source => source.HintName.Contains(hintNamePart, StringComparison.Ordinal))
            .Select(static source => source.SourceText.ToString()));
    }
}
