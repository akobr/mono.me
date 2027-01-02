using Microsoft.CodeAnalysis;

namespace _42.Crumble.SourceGenerator;

/// <summary>Generates a grain for each crumb. See <see cref="CrumbSourceGenerator"/> for everything else.</summary>
[Generator(LanguageNames.CSharp)]
internal sealed class GrainSourceGenerator(bool usePreCompilationPhase) : CrumbSourceGenerator(new OrleansHost(), usePreCompilationPhase)
{
    public GrainSourceGenerator()
        : this(usePreCompilationPhase: true)
    {
    }
}
