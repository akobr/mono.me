using System.Text;
using _42.Crumble.SourceGenerator.Emit;
using _42.Crumble.SourceGenerator.Model;
using Microsoft.CodeAnalysis;

namespace _42.Crumble.SourceGenerator;

/// <summary>Runs each crumb in a grain, whose key is the key of the context.</summary>
internal sealed class OrleansHost : CrumbHost
{
    public override ExecutorService Service { get; } = new("global::Orleans.IGrainFactory", "grainFactory");

    public override DiagnosticDescriptor MissingPreCompilationPhase => OrleansDiagnostics.NoPreCompilationPhase;

    public override void WriteExecutorMethod(StringBuilder source, CrumbModel crumb)
    {
        source.AppendLine($"        var grain = global::_42.Crumble.CrumbGrainFactoryExtensions.GetCrumbGrain<{GrainEmitter.InterfaceName(crumb)}>({Service.Field}, {GeneratedCode.ContextProviderField});");
        source.AppendLine($"        return grain.ExecuteCrumb({GeneratedCode.Argument(crumb)});");
    }

    public override void WriteCrumb(StringBuilder source, CrumbClassModel @class, CrumbModel crumb) => GrainEmitter.Write(source, @class, crumb);

    public override IEnumerable<(string HintName, string Source)> EmitAssemblyFiles(IReadOnlyCollection<CrumbClassModel> classes, string @namespace, string suffix)
    {
        var body = new StringBuilder();

        foreach (var @class in classes)
        {
            foreach (var crumb in @class.Crumbs)
            {
                body.AppendLine($"        @this.RegisterCrumb({GeneratedCode.Literal(crumb.Key)}, typeof({@class.GlobalPrefix}{GrainEmitter.InterfaceName(crumb)}));");
            }
        }

        yield return ("CrumbToGrainRegistrations.g.cs", CrumbAssemblyEmitter.WrapInExtensionClass(
            @namespace,
            $"CrumbToGrainRegisterExtensions_{suffix}",
            "public static global::_42.Crumble.ICrumbToGrainRegister RegisterCrumbs(this global::_42.Crumble.ICrumbToGrainRegister @this)",
            body.ToString()));
    }

    public override void WriteRegistrations(StringBuilder source)
    {
        source.AppendLine("        global::Microsoft.Extensions.DependencyInjection.OptionsServiceCollectionExtensions.Configure<global::_42.Crumble.CrumbToGrainRegistryOptions>(@this, config => config.RegisterCrumbs());");
    }

    public override IEnumerable<(DiagnosticDescriptor Rule, string[] Arguments)> Check(IMethodSymbol crumb, string name)
    {
        return SerializerCheck.FindTypesWithoutSerializer(crumb)
            .Select(type => (OrleansDiagnostics.MissingSerializer, new[] { name, type.ToDisplayString() }));
    }
}
