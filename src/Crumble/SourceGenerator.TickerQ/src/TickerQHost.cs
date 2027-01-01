using System.Text;
using _42.Crumble.SourceGenerator.Emit;
using _42.Crumble.SourceGenerator.Model;
using Microsoft.CodeAnalysis;

namespace _42.Crumble.SourceGenerator;

/// <summary>Runs each crumb as a job of TickerQ, which the runtime adds for a call. The job finds the crumb by its key.</summary>
internal sealed class TickerQHost : CrumbHost
{
    private const string Namespace = "global::_42.Crumble";

    public override ExecutorService Service { get; } = new($"{Namespace}.TickerQCrumbRunner", "runner");

    /// <summary>No other generator has to see what this one writes: it has no <c>[TickerFunction]</c>.</summary>
    public override DiagnosticDescriptor? MissingPreCompilationPhase => null;

    public override void WriteExecutorMethod(StringBuilder source, CrumbModel crumb)
    {
        source.AppendLine($"        var flow = new {Namespace}.TickerQFlowClient({Service.Field}, {GeneratedCode.ContextProviderField});");
        source.AppendLine($"        return flow.ExecuteCrumbAsync{TypeArguments(crumb)}({GeneratedCode.Literal(crumb.Key)}{(crumb.InputType is null ? string.Empty : ", input")});");
    }

    public override void WriteCrumb(StringBuilder source, CrumbClassModel @class, CrumbModel crumb)
    {
        var factory = crumb.OutputType is null ? "Create" : "CreateWithOutput";
        var isSynchronized = crumb.IsSingleAndSynchronized ? "true" : "false";
        var parameters = GeneratedCode.Join(GeneratedCode.Parameter(crumb), $"{Namespace}.ICrumbExecutionContext runContext");

        source.AppendLine(GeneratedCode.Attribute);
        source.AppendLine($"internal static class {ClassName(crumb)}");
        source.AppendLine("{");
        source.AppendLine($"    public static {Namespace}.TickerQCrumb Crumb {{ get; }} = {Namespace}.TickerQCrumb.{factory}{TypeArguments(crumb)}(Run, isSingleAndSynchronized: {isSynchronized});");
        source.AppendLine();
        source.AppendLine($"    private static async {GeneratedCode.ResultType(crumb)} Run({Namespace}.ICrumbExecutorFactory executorFactory, {parameters})");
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

        yield return ("TickerQCrumbRegistrations.g.cs", CrumbAssemblyEmitter.WrapInExtensionClass(
            @namespace,
            $"TickerQCrumbRegisterExtensions_{suffix}",
            $"public static {Namespace}.TickerQCrumbOptions RegisterCrumbs(this {Namespace}.TickerQCrumbOptions @this)",
            body.ToString()));
    }

    public override void WriteRegistrations(StringBuilder source)
    {
        source.AppendLine($"        global::Microsoft.Extensions.DependencyInjection.OptionsServiceCollectionExtensions.Configure<{Namespace}.TickerQCrumbOptions>(@this, options => options.RegisterCrumbs());");
    }

    public override IEnumerable<(DiagnosticDescriptor Rule, string[] Arguments)> Check(IMethodSymbol crumb, string name)
    {
        return JsonCheck.FindTypesWithoutJson(crumb)
            .Select(type => (TickerQDiagnostics.NoJson, new[] { name, type.ToDisplayString() }));
    }

    private static string ClassName(CrumbModel crumb) => $"{crumb.GeneratedName}Job";

    private static string TypeArguments(CrumbModel crumb) => (crumb.InputType, crumb.OutputType) switch
    {
        (null, null) => string.Empty,
        ({ } input, null) => $"<{input}>",
        (null, { } output) => $"<{output}>",
        ({ } input, { } output) => $"<{input}, {output}>",
    };
}
