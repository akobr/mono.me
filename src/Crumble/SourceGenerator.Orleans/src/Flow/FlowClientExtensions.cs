using System.Text;
using _42.Crumble.SourceGenerator.Emit;

namespace _42.Crumble.SourceGenerator.Flow;

/// <summary>
/// The methods that call a crumb by a delegate, written into every project with the generator, and only there: without
/// the generator nothing would replace the calls, so they must not compile.
/// </summary>
internal static class FlowClientExtensions
{
    public const string Namespace = "_42.Crumble";
    public const string ClassName = "FlowClientCrumbExtensions";
    public const string HintName = "FlowClientCrumbExtensions.g.cs";

    public static string Emit()
    {
        var source = new StringBuilder();
        source.AppendLine(GeneratedCode.Header);
        source.AppendLine($"namespace {Namespace}");
        source.AppendLine("{");
        source.AppendLine("    /// <summary>");
        source.AppendLine("    /// Calls a crumb by the name of its method. The source generator replaces each call with the call by the key of the");
        source.AppendLine("    /// crumb, so <c>crumb</c> must be the name of a method with <c>[Crumb]</c>. The delegate itself is never used.");
        source.AppendLine("    /// </summary>");

        // embedded: a project that sees the internals of another one still finds only its own methods
        source.AppendLine("    [global::Microsoft.CodeAnalysis.Embedded]");
        source.AppendLine($"    {GeneratedCode.Attribute}");
        source.AppendLine($"    internal static class {ClassName}");
        source.AppendLine("    {");

        foreach (var form in FlowCallForm.All)
        {
            source.AppendLine($"        /// <summary>{Describe(form)}</summary>");
            source.AppendLine($"        {form.Signature(form.Method)} => throw NotReplaced();");
            source.AppendLine();
        }

        source.AppendLine("        private static global::System.NotSupportedException NotReplaced()");
        source.AppendLine("        {");
        source.AppendLine("            return new global::System.NotSupportedException(\"The source generator of Crumble did not replace this call of a crumb. The build reports why with a CRUMB error. Call the crumb by its key from CrumbKeys instead.\");");
        source.AppendLine("        }");
        source.AppendLine("    }");
        source.AppendLine("}");
        return source.ToString();
    }

    private static string Describe(FlowCallForm form)
    {
        var crumb = form.HasInput ? "a crumb with an input" : "a crumb without an input";

        return form switch
        {
            { Method: FlowCallForm.StartMethod } => $"Starts {crumb}, does not wait for it, and gives the id of the execution.",
            { HasOutput: true } => $"Runs {crumb} and gives its output.",
            _ => $"Runs {crumb}. The task ends with the crumb.",
        };
    }
}
