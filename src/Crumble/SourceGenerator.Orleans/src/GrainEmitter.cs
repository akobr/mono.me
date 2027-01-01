using System.Text;
using _42.Crumble.SourceGenerator.Emit;
using _42.Crumble.SourceGenerator.Model;

namespace _42.Crumble.SourceGenerator;

/// <summary>Writes the grain of a crumb: its interface, and the class that runs the crumb.</summary>
internal static class GrainEmitter
{
    public static string InterfaceName(CrumbModel crumb) => $"I{ClassName(crumb)}";

    public static void Write(StringBuilder source, CrumbClassModel @class, CrumbModel crumb)
    {
        source.AppendLine(GeneratedCode.Attribute);
        source.AppendLine($"public interface {InterfaceName(crumb)} : {Contract(crumb)}");
        source.AppendLine("{");
        source.AppendLine("    // no member");
        source.AppendLine("}");
        source.AppendLine();
        source.AppendLine(GeneratedCode.Attribute);

        if (!crumb.IsSingleAndSynchronized)
        {
            source.AppendLine("[global::Orleans.Concurrency.StatelessWorker]");
        }

        source.AppendLine($"public class {ClassName(crumb)}(global::_42.Crumble.ICrumbExecutorFactory executorFactory) : global::Orleans.Grain, {InterfaceName(crumb)}");
        source.AppendLine("{");
        WriteEntries(source, crumb);
        source.AppendLine($"    private async {GeneratedCode.ResultType(crumb)} RunCrumb({GeneratedCode.Join(GeneratedCode.Parameter(crumb), "global::System.Guid? executionId")})");
        source.AppendLine("    {");
        CrumbRunEmitter.Write(source, @class, crumb, "executorFactory", "global::_42.Crumble.OrleansCrumbExecutionContext.FromGrain(this, executionId)");
        source.AppendLine("    }");
        source.AppendLine("}");
        source.AppendLine();
    }

    private static string ClassName(CrumbModel crumb) => $"{crumb.GeneratedName}Grain";

    /// <summary>The methods of the grain contract, which all run the crumb by <c>RunCrumb</c>.</summary>
    private static void WriteEntries(StringBuilder source, CrumbModel crumb)
    {
        var parameter = GeneratedCode.Parameter(crumb);
        WriteEntry($"public {GeneratedCode.ResultType(crumb)} ExecuteCrumb({parameter})", "null");

        if (crumb.OutputType is not null)
        {
            WriteEntry($"{GeneratedCode.Task} {BaseContract(crumb)}.ExecuteCrumb({parameter})", "null");
        }

        WriteEntry($"public {GeneratedCode.Task} StartCrumb({GeneratedCode.Join(parameter, "global::System.Guid executionId")})", "executionId");

        void WriteEntry(string signature, string executionId)
        {
            source.AppendLine($"    {signature}");
            source.AppendLine("    {");
            source.AppendLine($"        return RunCrumb({GeneratedCode.Join(GeneratedCode.Argument(crumb), executionId)});");
            source.AppendLine("    }");
            source.AppendLine();
        }
    }

    private static string Contract(CrumbModel crumb)
    {
        return (crumb.OutputType, crumb.InputType) switch
        {
            (null, _) => BaseContract(crumb),
            (_, null) => $"global::_42.Crumble.ICrumbGrainWithOutput<{crumb.OutputType}>",
            _ => $"global::_42.Crumble.ICrumbGrainWithOutput<{crumb.OutputType}, {crumb.InputType}>",
        };
    }

    private static string BaseContract(CrumbModel crumb)
    {
        return crumb.InputType is null
            ? "global::_42.Crumble.ICrumbGrain"
            : $"global::_42.Crumble.ICrumbGrain<{crumb.InputType}>";
    }
}
