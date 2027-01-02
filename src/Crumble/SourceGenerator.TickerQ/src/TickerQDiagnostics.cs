using Microsoft.CodeAnalysis;

namespace _42.Crumble.SourceGenerator;

/// <summary>What is reported only on TickerQ, besides the shared diagnostics.</summary>
internal static class TickerQDiagnostics
{
    public static readonly DiagnosticDescriptor NoJson = new(
        "CRUMB0016",
        "Crumb type cannot be carried by a job",
        "The crumb '{0}' uses the type '{1}', which cannot be JSON. A job of TickerQ carries the input and the output as JSON, so calling the crumb fails at runtime with NotSupportedException. Use another type, or suppress this warning if the application has a converter for it.",
        "Crumble",
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true);
}
