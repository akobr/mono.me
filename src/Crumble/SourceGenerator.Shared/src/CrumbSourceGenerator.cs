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
/// The source generator of each host. It generates what runs each crumb on <paramref name="host"/>, an executor for each
/// class with crumbs, and the registrations of the assembly, and replaces the calls that name a crumb by a delegate with
/// calls by its key. A host derives a class with <see cref="GeneratorAttribute"/> and a constructor without parameters.
/// </summary>
/// <param name="host">What the host adds.</param>
/// <param name="usePreCompilationPhase">Lets tests take the path of a compiler without the pre-compilation phase.</param>
/// <remarks>
/// Roslyn shows a generator's output to other generators only from the pre-compilation phase, and some of them must see what
/// this one writes: the one of Orleans writes proxies for the grains. That phase has no compilation, so crumbs are read from
/// the text of the source files, which the targets file passes as additional files. For the code analysis of Rider it passes
/// itself instead, and crumbs are read from the compilation in the standard phase.
/// See docs/Crumble/source-generator-issue.md.
/// </remarks>
internal abstract class CrumbSourceGenerator(CrumbHost host, bool usePreCompilationPhase) : IIncrementalGenerator
{
    public const string FilesTrackingName = "Crumble.Files";

    public const string CompilationFilesTrackingName = "Crumble.CompilationFiles";

    public const string FlowCallsTrackingName = "Crumble.FlowCalls";

    private const string TargetsFilePrefix = "42.Crumble.SourceGenerator.";
    private const string TargetsFileExtension = ".targets";

    /// <summary>
    /// Whether an additional file is the targets file of a generator, which stands for "read the crumbs from the
    /// compilation". Each package has the file under its own name, and this repository under one without a host.
    /// </summary>
    public static bool IsTargetsFile(string path)
    {
        var name = Path.GetFileName(path);

        return name.StartsWith(TargetsFilePrefix, StringComparison.OrdinalIgnoreCase)
               && name.EndsWith(TargetsFileExtension, StringComparison.OrdinalIgnoreCase);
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
            .Where(static text => IsTargetsFile(text.Path))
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
        var hasPreCompilationPhase = usePreCompilationPhase && PreCompilationOutput.TryRegister(context, host, files, allFiles);

        if (!hasPreCompilationPhase)
        {
            // Without the phase the output stays invisible to other generators. An editor needs only the declarations for its
            // code analysis, so the same output is still useful there, and a host that needs the phase reports a real build.
            RegisterStandardOutput(context, files, allFiles);
        }

        RegisterStandardOutput(context, compilationFiles, allCompilationFiles);

        var declarations = context.SyntaxProvider
            .ForAttributeWithMetadataName(
                CrumbValidator.CrumbAttributeName,
                static (node, _) => node is MethodDeclarationSyntax,
                (crumb, token) => CrumbValidator.ReadDeclaration(crumb, host, token))
            .Collect();

        context.RegisterSourceOutput(
            declarations.Combine(allFiles).Combine(allCompilationFiles.Combine(readsCompilation)),
            (output, input) =>
            {
                var ((declared, fromAdditionalFiles), (fromCompilation, isCompilationRead)) = input;

                CrumbValidator.Report(
                    output,
                    host,
                    declared,
                    isCompilationRead ? fromCompilation : fromAdditionalFiles,
                    isExpectedPhase: isCompilationRead || hasPreCompilationPhase);
            });

        RegisterFlowCalls(context);
    }

    /// <summary>
    /// The calls need only the crumbs they name, so this works in every compiler. The interceptors are an ordinary output,
    /// and not one that an editor may skip, because <see cref="FlowCallAnalyzer"/> looks for them. It also reports what is
    /// wrong with a call.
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
            if (FlowInterceptorEmitter.Emit(all) is { } source)
            {
                output.AddSource(FlowInterceptorEmitter.HintName, source);
            }
        });
    }

    private void RegisterStandardOutput(
        IncrementalGeneratorInitializationContext context,
        IncrementalValuesProvider<CrumbFileModel> files,
        IncrementalValueProvider<ImmutableArray<CrumbFileModel>> allFiles)
    {
        context.RegisterSourceOutput(files, (output, file) => output.AddSource(file.HintName, CrumbFileEmitter.Emit(file, host)));
        context.RegisterSourceOutput(allFiles, (output, all) =>
        {
            foreach (var (hintName, source) in CrumbAssemblyEmitter.Emit(all, host))
            {
                output.AddSource(hintName, source);
            }
        });
    }
}
