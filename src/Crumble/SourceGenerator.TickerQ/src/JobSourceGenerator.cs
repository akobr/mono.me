using Microsoft.CodeAnalysis;

namespace _42.Crumble.SourceGenerator;

/// <summary>Generates what runs each crumb as a job of TickerQ. See <see cref="CrumbSourceGenerator"/> for everything else.</summary>
[Generator(LanguageNames.CSharp)]
internal sealed class JobSourceGenerator() : CrumbSourceGenerator(new TickerQHost(), usePreCompilationPhase: true)
{
    // no member
}
