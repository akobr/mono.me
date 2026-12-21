using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Orleans.CodeGenerator;

namespace _42.Crumble.SourceGenerator.UnitTests;

/// <summary>
/// Runs the Crumble and Orleans generators together, as the compiler of a consumer does, over sources passed both as
/// source files and as additional files.
/// </summary>
internal static class GeneratorRunner
{
    private static readonly ImmutableArray<MetadataReference> References =
        ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
        .Split(Path.PathSeparator)
        .Select(static path => (MetadataReference)MetadataReference.CreateFromFile(path))
        .ToImmutableArray();

    public static AdditionalText ReadsCompilationMarker { get; } = new InMemoryText($"C:/package/build/{GrainSourceGenerator.ReadsCompilationFileName}", "<Project />");

    public static GeneratorOutcome Run(params string[] sources) => Run(new GeneratorRunOptions(), sources);

    public static GeneratorOutcome Run(GeneratorRunOptions options, params string[] sources)
    {
        var parseOptions = new CSharpParseOptions(LanguageVersion.Latest, preprocessorSymbols: options.PreprocessorSymbols);
        var files = sources.Select(static (text, index) => (Path: $"C:/crumbs/File{index}.cs", Text: text)).ToArray();

        var compilation = CSharpCompilation.Create(
            "Crumbs",
            files.Select(file => CSharpSyntaxTree.ParseText(file.Text, parseOptions, file.Path)),
            References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

        IEnumerable<AdditionalText> additionalTexts = options switch
        {
            { ReadsCompilation: true } => [ReadsCompilationMarker],
            { IncludeSourcesAsAdditionalFiles: true } => files.Select(static file => new InMemoryText(file.Path, file.Text)),
            _ => [],
        };

        var driver = CreateDriver(options.UsePreCompilationPhase, additionalTexts, parseOptions, options.IncludeOrleans);

        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out var output, out var diagnostics);
        return new GeneratorOutcome(driver.GetRunResult(), output, diagnostics);
    }

    public static GeneratorDriver CreateDriver(bool usePreCompilationPhase, IEnumerable<AdditionalText> additionalTexts, CSharpParseOptions parseOptions, bool includeOrleans = true)
    {
        var crumble = new GrainSourceGenerator(usePreCompilationPhase).AsSourceGenerator();

        return CSharpGeneratorDriver.Create(
            includeOrleans ? [crumble, new OrleansSerializationSourceGenerator().AsSourceGenerator()] : [crumble],
            additionalTexts,
            parseOptions,
            driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true));
    }

    public static CSharpCompilation CreateCompilation(CSharpParseOptions parseOptions, params (string Path, string Text)[] files)
    {
        return CSharpCompilation.Create(
            "Crumbs",
            files.Select(file => CSharpSyntaxTree.ParseText(file.Text, parseOptions, file.Path)),
            References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
    }
}
