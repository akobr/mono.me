using System.Collections.Immutable;
using _42.Crumble.SourceGenerator.Discovery;
using _42.Crumble.SourceGenerator.Emit;
using _42.Crumble.SourceGenerator.Flow;
using _42.Crumble.SourceGenerator.Model;
using _42.Crumble.SourceGenerator.Validation;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace _42.Crumble.SourceGenerator;

/// <summary>
/// Generates a grain for each crumb, an executor for each class with crumbs, and the registrations of the assembly, and
/// replaces the calls that name a crumb by a delegate with calls by its key.
/// </summary>
/// <remarks>
/// Roslyn shows a generator's output to other generators only from the pre-compilation phase, and the Orleans generator
/// must see the grains to write their proxies. That phase has no compilation, so crumbs are read from the text of the
/// source files, which 42.Crumble.SourceGenerator.Orleans.targets passes as additional files. For the code analysis of
/// Rider it passes itself instead, and crumbs are read from the compilation in the standard phase.
/// See docs/Crumble/source-generator-issue.md.
/// </remarks>
[Generator(LanguageNames.CSharp)]
internal sealed class GrainSourceGenerator : IIncrementalGenerator
{
    public const string FilesTrackingName = "Crumble.Files";

    public const string CompilationFilesTrackingName = "Crumble.CompilationFiles";

    public const string FlowCallsTrackingName = "Crumble.FlowCalls";

    /// <summary>The additional file that stands for "read the crumbs from the compilation".</summary>
    public const string ReadsCompilationFileName = "42.Crumble.SourceGenerator.Orleans.targets";

    private readonly bool _usePreCompilationPhase;

    public GrainSourceGenerator()
        : this(usePreCompilationPhase: true)
    {
    }

    /// <summary>Lets tests take the path of a host without the pre-compilation phase.</summary>
    internal GrainSourceGenerator(bool usePreCompilationPhase)
    {
        _usePreCompilationPhase = usePreCompilationPhase;
    }

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var files = context.AdditionalTextsProvider
            .Where(static text => text.Path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            .Combine(context.ParseOptionsProvider)
            .Select(static (input, token) => CrumbSyntaxReader.Read(input.Left, (CSharpParseOptions)input.Right, token))
            .Where(static file => file is not null)
            .Select(static (file, _) => file!)
            .WithTrackingName(FilesTrackingName);

        var readsCompilation = context.AdditionalTextsProvider
            .Where(static text => string.Equals(Path.GetFileName(text.Path), ReadsCompilationFileName, StringComparison.OrdinalIgnoreCase))
            .Collect()
            .Select(static (texts, _) => texts.Length > 0);

        // Empty unless the compilation is to be read, and then there are no sources in the additional files.
        var compilationFiles = context.CompilationProvider
            .Combine(readsCompilation)
            .SelectMany(static (input, _) => input.Right ? input.Left.SyntaxTrees : [])
            .Select(static (tree, token) => CrumbSyntaxReader.Read(tree, token))
            .Where(static file => file is not null)
            .Select(static (file, _) => file!)
            .WithTrackingName(CompilationFilesTrackingName);

        var allFiles = files.Collect();
        var allCompilationFiles = compilationFiles.Collect();
        var hasPreCompilationPhase = _usePreCompilationPhase && PreCompilationOutput.TryRegister(context, files, allFiles);

        if (!hasPreCompilationPhase)
        {
            // Without the phase the grains stay invisible to the Orleans generator. An editor needs only the declarations
            // for its code analysis, so the same output is still useful there, and CRUMB0009 covers a real build.
            RegisterStandardOutput(context, files, allFiles);
        }

        RegisterStandardOutput(context, compilationFiles, allCompilationFiles);

        var declarations = context.SyntaxProvider
            .ForAttributeWithMetadataName(
                CrumbValidator.CrumbAttributeName,
                static (node, _) => node is MethodDeclarationSyntax,
                CrumbValidator.ReadDeclaration)
            .Collect();

        context.RegisterSourceOutput(
            declarations.Combine(allFiles).Combine(allCompilationFiles.Combine(readsCompilation)),
            (output, input) =>
            {
                var ((declared, fromAdditionalFiles), (fromCompilation, isCompilationRead)) = input;

                CrumbValidator.Report(
                    output,
                    declared,
                    isCompilationRead ? fromCompilation : fromAdditionalFiles,
                    isExpectedPhase: isCompilationRead || hasPreCompilationPhase);
            });

        RegisterFlowCalls(context);
    }

    /// <summary>
    /// The calls need only the crumbs they name, so this works in every host. The interceptors are an ordinary output,
    /// and not one that an editor may skip, because <see cref="FlowCallAnalyzer"/> looks for them.
    /// </summary>
    private static void RegisterFlowCalls(IncrementalGeneratorInitializationContext context)
    {
        context.RegisterPostInitializationOutput(static output =>
        {
            output.AddEmbeddedAttributeDefinition();
            output.AddSource(FlowClientExtensions.HintName, FlowClientExtensions.Emit());
        });

        var calls = context.SyntaxProvider
            .CreateSyntaxProvider(static (node, _) => FlowCallReader.IsCandidate(node), FlowCallReader.Read)
            .Where(static call => call is not null)
            .Select(static (call, _) => call!)
            .WithTrackingName(FlowCallsTrackingName)
            .Collect();

        context.RegisterSourceOutput(calls, static (output, all) =>
        {
            foreach (var problem in all.Select(static call => call.Problem))
            {
                if (problem is not null)
                {
                    output.ReportDiagnostic(problem.ToDiagnostic());
                }
            }

            if (FlowInterceptorEmitter.Emit(all) is { } source)
            {
                output.AddSource(FlowInterceptorEmitter.HintName, source);
            }
        });
    }

    private static void RegisterStandardOutput(
        IncrementalGeneratorInitializationContext context,
        IncrementalValuesProvider<CrumbFileModel> files,
        IncrementalValueProvider<ImmutableArray<CrumbFileModel>> allFiles)
    {
        context.RegisterSourceOutput(files, static (output, file) => output.AddSource(file.HintName, CrumbFileEmitter.Emit(file)));
        context.RegisterSourceOutput(allFiles, static (output, all) =>
        {
            foreach (var (hintName, source) in CrumbAssemblyEmitter.Emit(all))
            {
                output.AddSource(hintName, source);
            }
        });
    }
}
