using System.Text;
using _42.Crumble.SourceGenerator.Emit;
using _42.Crumble.SourceGenerator.Model;
using Microsoft.CodeAnalysis;

namespace _42.Crumble.SourceGenerator;

/// <summary>Runs each crumb in the process of its caller, by the flow client of the tests.</summary>
internal sealed class InProcessHost : CrumbHost
{
    private const string Namespace = "global::_42.Crumble.InProcess";

    public override ExecutorService Service { get; } = new($"{Namespace}.InProcessCrumbRunner", "runner");

    /// <summary>No other generator has to see what this one writes.</summary>
    public override DiagnosticDescriptor? MissingPreCompilationPhase => null;

    public override void WriteExecutorMethod(StringBuilder source, CrumbModel crumb)
    {
        var types = (crumb.InputType, crumb.OutputType) switch
        {
            (null, null) => string.Empty,
            ({ } input, null) => $"<{input}>",
            (null, { } output) => $"<{output}>",
            ({ } input, { } output) => $"<{input}, {output}>",
        };

        source.AppendLine($"        var flow = new {Namespace}.InProcessFlowClient({Service.Field}, {GeneratedCode.ContextProviderField});");
        source.AppendLine($"        return flow.ExecuteCrumbAsync{types}({GeneratedCode.Literal(crumb.Key)}{(crumb.InputType is null ? string.Empty : ", input")});");
    }

    public override void WriteCrumb(StringBuilder source, CrumbClassModel @class, CrumbModel crumb)
    {
        var factory = (crumb.InputType, crumb.OutputType) switch
        {
            (null, null) => "Create",
            ({ } input, null) => $"Create<{input}>",
            (null, { } output) => $"CreateWithOutput<{output}>",
            ({ } input, { } output) => $"CreateWithOutput<{input}, {output}>",
        };

        var parameters = GeneratedCode.Join(GeneratedCode.Parameter(crumb), "global::_42.Crumble.ICrumbExecutionContext runContext");

        source.AppendLine(GeneratedCode.Attribute);
        source.AppendLine($"internal static class {ClassName(crumb)}");
        source.AppendLine("{");
        source.AppendLine($"    public static {Namespace}.InProcessCrumb Crumb {{ get; }} = {Namespace}.InProcessCrumb.{factory}(Run);");
        source.AppendLine();
        source.AppendLine($"    private static async {GeneratedCode.ResultType(crumb)} Run(global::_42.Crumble.ICrumbExecutorFactory executorFactory, {parameters})");
        source.AppendLine("    {");
        CrumbRunEmitter.Write(source, @class, crumb, "executorFactory", "runContext");
        source.AppendLine("    }");
        source.AppendLine("}");
        source.AppendLine();
    }

    public override IEnumerable<(string HintName, string Source)> EmitAssemblyFiles(IReadOnlyCollection<CrumbClassModel> classes, string @namespace, string suffix)
    {
        var body = new StringBuilder();

        foreach (var @class in classes)
        {
            foreach (var crumb in @class.Crumbs)
            {
                body.AppendLine($"        @this.RegisterCrumb({GeneratedCode.Literal(crumb.Key)}, {@class.GlobalPrefix}{ClassName(crumb)}.Crumb);");
            }
        }

        yield return ("InProcessCrumbRegistrations.g.cs", CrumbAssemblyEmitter.WrapInExtensionClass(
            @namespace,
            $"InProcessCrumbRegisterExtensions_{suffix}",
            $"public static {Namespace}.InProcessCrumbOptions RegisterCrumbs(this {Namespace}.InProcessCrumbOptions @this)",
            body.ToString()));
    }

    public override void WriteRegistrations(StringBuilder source)
    {
        source.AppendLine($"        global::Microsoft.Extensions.DependencyInjection.OptionsServiceCollectionExtensions.Configure<{Namespace}.InProcessCrumbOptions>(@this, options => options.RegisterCrumbs());");
    }

    private static string ClassName(CrumbModel crumb) => $"{crumb.GeneratedName}Run";
}
