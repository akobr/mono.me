using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using _42.Crumble.SourceGenerator.Emit;
using _42.Crumble.SourceGenerator.Model;
using Microsoft.CodeAnalysis;

namespace _42.Crumble.SourceGenerator;

/// <summary>
/// The only place that touches the experimental API, so that a compiler without it fails here and nowhere else.
/// The API is approved and the Razor generator of the SDK depends on it: https://github.com/dotnet/roslyn/issues/83089.
/// </summary>
internal static class PreCompilationOutput
{
    /// <summary>
    /// Registers the output in the pre-compilation phase, whose source every generator's standard phase sees.
    /// </summary>
    /// <returns><c>false</c> when this Roslyn does not have the phase.</returns>
    public static bool TryRegister(
        IncrementalGeneratorInitializationContext context,
        CrumbHost host,
        IncrementalValuesProvider<CrumbFileModel> files,
        IncrementalValueProvider<ImmutableArray<CrumbFileModel>> allFiles)
    {
        try
        {
            Register(context, host, files, allFiles);
            return true;
        }
        catch (Exception exception) when (exception is TypeLoadException or MissingMethodException)
        {
            // A generator built against a newer Roslyn does not load in an older compiler at all, so this happens only
            // where the version check passes without the API: Rider's own Roslyn has the assembly version 42.42.42.42, and
            // lacks the API before Rider 2026.3.
            return false;
        }
    }

    // Not inlined: entering this method is what throws when the type of the API's context does not exist.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Register(
        IncrementalGeneratorInitializationContext context,
        CrumbHost host,
        IncrementalValuesProvider<CrumbFileModel> files,
        IncrementalValueProvider<ImmutableArray<CrumbFileModel>> allFiles)
    {
#pragma warning disable RSEXPERIMENTAL007 // see the summary of this class
        context.RegisterPreCompilationSourceOutput(files, (output, file) => output.AddSource(file.HintName, CrumbFileEmitter.Emit(file, host)));
        context.RegisterPreCompilationSourceOutput(allFiles, (output, all) =>
        {
            foreach (var (hintName, source) in CrumbAssemblyEmitter.Emit(all, host))
            {
                output.AddSource(hintName, source);
            }
        });
#pragma warning restore RSEXPERIMENTAL007
    }
}
