using Microsoft.CodeAnalysis;

namespace _42.Crumble.SourceGenerator;

/// <summary>Generates a static class for each crumb. See <see cref="CrumbSourceGenerator"/> for everything else.</summary>
[Generator(LanguageNames.CSharp)]
internal sealed class InProcessSourceGenerator() : CrumbSourceGenerator(new InProcessHost(), usePreCompilationPhase: true)
{
    // no member
}
