using System.Text;
using _42.Crumble.SourceGenerator.Model;

namespace _42.Crumble.SourceGenerator.Emit;

/// <summary>
/// Writes the grains and executor members of one source file. The file gets the using directives of its source, and
/// so nothing else is imported: everything that is not a type written by the user is fully qualified.
/// </summary>
internal static class CrumbFileEmitter
{
    public static string Emit(CrumbFileModel file)
    {
        var source = new StringBuilder();
        source.AppendLine(GeneratedCode.Header);

        if (file.Usings.Length > 0)
        {
            source.AppendLine(file.Usings);
            source.AppendLine();
        }

        foreach (var @class in file.Classes)
        {
            foreach (var scope in @class.Scopes)
            {
                source.AppendLine($"namespace {GeneratedCode.Namespace(scope.Name)}");
                source.AppendLine("{");

                if (scope.Usings.Length > 0)
                {
                    source.AppendLine(scope.Usings);
                    source.AppendLine();
                }
            }

            WriteExecutor(source, @class);

            foreach (var crumb in @class.Crumbs)
            {
                WriteGrain(source, @class, crumb);
            }

            foreach (var _ in @class.Scopes)
            {
                source.AppendLine("}");
            }
        }

        return source.ToString();
    }

    private static void WriteExecutor(StringBuilder source, CrumbClassModel @class)
    {
        // the attribute cannot repeat on the parts of a type, so it is on the part in CrumbAssemblyEmitter
        source.AppendLine($"public partial interface I{@class.Name}Executor");
        source.AppendLine("{");

        foreach (var crumb in @class.Crumbs)
        {
            source.AppendLine($"    {Signature(crumb)};");
        }

        source.AppendLine("}");
        source.AppendLine();
        source.AppendLine($"public partial class {@class.Name}Executor : I{@class.Name}Executor");
        source.AppendLine("{");

        foreach (var crumb in @class.Crumbs)
        {
            var argument = crumb.InputType is null ? string.Empty : "input";
            source.AppendLine($"    public {Signature(crumb)}");
            source.AppendLine("    {");
            source.AppendLine($"        var grain = global::_42.Crumble.CrumbGrainFactoryExtensions.GetCrumbGrain<{crumb.GrainInterfaceName}>({CrumbAssemblyEmitter.GrainFactoryField}, {CrumbAssemblyEmitter.ContextProviderField});");
            source.AppendLine($"        return grain.ExecuteCrumb({argument});");
            source.AppendLine("    }");
            source.AppendLine();
        }

        source.AppendLine("}");
        source.AppendLine();
    }

    private static void WriteGrain(StringBuilder source, CrumbClassModel @class, CrumbModel crumb)
    {
        var parameter = crumb.InputType is null ? string.Empty : $"{crumb.InputType} input";
        var argument = crumb.InputType is null ? string.Empty : "input";
        var result = ResultType(crumb);

        source.AppendLine(GeneratedCode.Attribute);
        source.AppendLine($"public interface {crumb.GrainInterfaceName} : {GrainContract(crumb)}");
        source.AppendLine("{");
        source.AppendLine("    // no member");
        source.AppendLine("}");
        source.AppendLine();
        source.AppendLine(GeneratedCode.Attribute);

        if (!crumb.IsSingleAndSynchronized)
        {
            source.AppendLine("[global::Orleans.Concurrency.StatelessWorker]");
        }

        source.AppendLine($"public class {crumb.GrainClassName}(global::_42.Crumble.ICrumbExecutorFactory executorFactory) : global::Orleans.Grain, {crumb.GrainInterfaceName}");
        source.AppendLine("{");
        WriteEntries(source, crumb, parameter, argument);
        source.AppendLine($"    private async {result} RunCrumb({Join(parameter, "global::System.Guid? executionId")})");
        source.AppendLine("    {");
        source.AppendLine("        await using var executor = executorFactory.CreateExecutor();");
        source.AppendLine("        var executionContext = global::_42.Crumble.OrleansCrumbExecutionContext.FromGrain(this, executionId);");
        source.AppendLine("        executor.PrepareExecutionContext(executionContext);");
        source.AppendLine($"        var instance = executor.CreateCrumbInstance<{@class.GlobalPrefix}{GeneratedCode.Identifier(@class.Name)}>();");

        if (crumb.OutputType is not null)
        {
            source.AppendLine($"        {crumb.OutputType} output = default!;");
        }

        source.AppendLine();
        source.AppendLine("        var context = new global::_42.Crumble.CrumbInnerExecutionContext()");
        source.AppendLine("        {");
        source.AppendLine($"            CrumbKey = {GeneratedCode.Literal(crumb.Key)},");
        source.AppendLine("            Instance = instance,");
        source.AppendLine($"            Input = {(crumb.InputType is null ? "null" : "input")},");
        source.AppendLine("            ExecutionContext = executionContext,");
        source.AppendLine("            Settings = new global::_42.Crumble.CrumbExecutionSetting(),");
        source.AppendLine("        };");
        source.AppendLine();
        source.AppendLine("        await executor.ExecuteCrumbWithMiddlewares(");
        source.AppendLine("            context,");
        WriteCall(source, crumb, argument);

        if (crumb.OutputType is not null)
        {
            source.AppendLine();
            source.AppendLine("        return output;");
        }

        source.AppendLine("    }");
        source.AppendLine("}");
        source.AppendLine();
    }

    /// <summary>The methods of the grain contract, which all run the crumb by <c>RunCrumb</c>.</summary>
    private static void WriteEntries(StringBuilder source, CrumbModel crumb, string parameter, string argument)
    {
        WriteEntry($"public {ResultType(crumb)} ExecuteCrumb({parameter})", "null");

        if (crumb.OutputType is not null)
        {
            WriteEntry($"{GeneratedCode.Task} {BaseGrainContract(crumb)}.ExecuteCrumb({parameter})", "null");
        }

        WriteEntry($"public {GeneratedCode.Task} StartCrumb({Join(parameter, "global::System.Guid executionId")})", "executionId");

        void WriteEntry(string signature, string executionId)
        {
            source.AppendLine($"    {signature}");
            source.AppendLine("    {");
            source.AppendLine($"        return RunCrumb({Join(argument, executionId)});");
            source.AppendLine("    }");
            source.AppendLine();
        }
    }

    private static string Join(string first, string second) => first.Length > 0 ? $"{first}, {second}" : second;

    private static void WriteCall(StringBuilder source, CrumbModel crumb, string argument)
    {
        var call = $"instance.{GeneratedCode.Identifier(crumb.Method)}({argument})";

        if (crumb.IsAsync)
        {
            source.AppendLine("            async () =>");
            source.AppendLine("            {");
            source.AppendLine(crumb.OutputType is null
                ? $"                await {call};"
                : $"                output = await {call};");
        }
        else
        {
            // Such a crumb blocks while it waits for a call. On the turn of its grain it would wait forever, because Orleans
            // needs that turn to send the call and to give the answer back.
            source.AppendLine($"            () => {GeneratedCode.Task}.Run(() =>");
            source.AppendLine("            {");
            source.AppendLine(crumb.OutputType is null
                ? $"                {call};"
                : $"                output = {call};");
        }

        if (crumb.OutputType is not null)
        {
            source.AppendLine("                context.Output = output;");
        }

        source.AppendLine(crumb.IsAsync ? "            });" : "            }));");
    }

    private static string Signature(CrumbModel crumb)
    {
        var parameter = crumb.InputType is null ? string.Empty : $"{crumb.InputType} input";
        return $"{ResultType(crumb)} {GeneratedCode.Identifier(crumb.Method)}({parameter})";
    }

    private static string ResultType(CrumbModel crumb)
    {
        return crumb.OutputType is null ? GeneratedCode.Task : $"{GeneratedCode.Task}<{crumb.OutputType}>";
    }

    private static string GrainContract(CrumbModel crumb)
    {
        return (crumb.OutputType, crumb.InputType) switch
        {
            (null, null) => "global::_42.Crumble.ICrumbGrain",
            (null, _) => $"global::_42.Crumble.ICrumbGrain<{crumb.InputType}>",
            (_, null) => $"global::_42.Crumble.ICrumbGrainWithOutput<{crumb.OutputType}>",
            _ => $"global::_42.Crumble.ICrumbGrainWithOutput<{crumb.OutputType}, {crumb.InputType}>",
        };
    }

    private static string BaseGrainContract(CrumbModel crumb)
    {
        return crumb.InputType is null
            ? "global::_42.Crumble.ICrumbGrain"
            : $"global::_42.Crumble.ICrumbGrain<{crumb.InputType}>";
    }
}
