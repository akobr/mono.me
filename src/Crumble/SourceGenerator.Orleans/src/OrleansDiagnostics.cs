using _42.Crumble.SourceGenerator.Validation;
using Microsoft.CodeAnalysis;

namespace _42.Crumble.SourceGenerator;

/// <summary>What is reported only on Orleans, besides <see cref="CrumbDiagnostics"/>.</summary>
internal static class OrleansDiagnostics
{
    public static readonly DiagnosticDescriptor MissingSerializer = new(
        "CRUMB0007",
        "Crumb type has no Orleans serializer",
        "The crumb '{0}' uses the type '{1}', which has no [GenerateSerializer]. Calling it fails at runtime with CodecNotFoundException. Add the attribute, or suppress this warning if the type has a surrogate.",
        "Crumble",
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor NoPreCompilationPhase = new(
        "CRUMB0009",
        "Compiler has no pre-compilation phase",
        "This compiler does not support RegisterPreCompilationSourceOutput, so the Orleans generator cannot see the crumb grains. In an editor with its own Roslyn this does no harm. In a build, calling a crumb fails at runtime: use a .NET SDK with Roslyn 5.9 or newer.",
        "Crumble",
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true);
}
