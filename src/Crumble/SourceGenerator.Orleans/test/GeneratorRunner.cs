using System.Collections.Immutable;
using System.Text;
using _42.Crumble.SourceGenerator.Flow;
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
    /// <summary>The name of the targets file in the package, which NuGet imports only under the name of the package.</summary>
    public const string PackageTargetsFile = "42.Crumble.SourceGenerator.Orleans.targets";

    /// <summary>The name of the same file in this repository, where each generator shares it.</summary>
    public const string SharedTargetsFile = "42.Crumble.SourceGenerator.targets";

    private static readonly ImmutableArray<MetadataReference> References =
        ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
        .Split(Path.PathSeparator)
        .Select(static path => (MetadataReference)MetadataReference.CreateFromFile(path))
        .ToImmutableArray();

    /// <summary>As the targets file sets it for a consumer.</summary>
    public static CSharpParseOptions ParseOptions { get; } = new CSharpParseOptions(LanguageVersion.Latest)
        .WithFeatures([new("InterceptorsNamespaces", FlowInterceptorEmitter.Namespace)]);

    public static AdditionalText ReadsCompilationMarker { get; } = CreateMarker(PackageTargetsFile);

    public static GeneratorOutcome Run(params string[] sources) => Run(new GeneratorRunOptions(), sources);

    public static GeneratorOutcome Run(GeneratorRunOptions options, params string[] sources)
    {
        var parseOptions = ParseOptions.WithPreprocessorSymbols(options.PreprocessorSymbols);
        var files = sources.Select(static (text, index) => (Path: $"C:/crumbs/File{index}.cs", Text: text)).ToArray();

        var compilation = CreateCompilation(parseOptions, files)
            .WithAssemblyName(options.AssemblyName)
            .AddReferences(options.Libraries);

        IEnumerable<AdditionalText> additionalTexts = options switch
        {
            { ReadsCompilationBy: { } targetsFile } => [CreateMarker(targetsFile)],
            { IncludeSourcesAsAdditionalFiles: true } => files.Select(static file => new InMemoryText(file.Path, file.Text)),
            _ => [],
        };

        var driver = CreateDriver(options.UsePreCompilationPhase, additionalTexts, parseOptions, options.IncludeOrleans);

        if (options.OtherGeneratorSource is { } otherSource)
        {
            driver = driver.AddGenerators([new OtherGenerator(options.OtherGeneratorHintName, otherSource).AsSourceGenerator()]);
        }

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
            files.Select(file => CSharpSyntaxTree.ParseText(file.Text, parseOptions, file.Path, Encoding.UTF8)),
            References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
    }

    private static InMemoryText CreateMarker(string targetsFile) => new($"C:/package/build/{targetsFile}", "<Project />");

    private sealed class OtherGenerator(string hintName, string source) : IIncrementalGenerator
    {
        public void Initialize(IncrementalGeneratorInitializationContext context)
        {
            context.RegisterSourceOutput(context.CompilationProvider, (output, _) => output.AddSource(hintName, source));
        }
    }
}
