using System.Text;
using _42.Crumble.SourceGenerator.Model;

namespace _42.Crumble.SourceGenerator.Emit;

/// <summary>
/// Writes the run of a crumb, which is the same on each host: the middleware, the tracer, the journal and the metrics see
/// every run in the same way.
/// </summary>
internal static class CrumbRunEmitter
{
    /// <summary>
    /// Writes the statements of an asynchronous method that returns <see cref="GeneratedCode.ResultType"/> and has the
    /// parameter of <see cref="GeneratedCode.Parameter"/>.
    /// </summary>
    /// <param name="source">What is written so far.</param>
    /// <param name="class">The class of the crumb.</param>
    /// <param name="crumb">The crumb.</param>
    /// <param name="executorFactory">The expression for the <c>ICrumbExecutorFactory</c>.</param>
    /// <param name="executionContext">
    /// The expression that creates the <c>ICrumbExecutionContext</c> of the run, with the key, the flags and the properties of
    /// the caller. The executor already exists when it is evaluated.
    /// </param>
    public static void Write(StringBuilder source, CrumbClassModel @class, CrumbModel crumb, string executorFactory, string executionContext)
    {
        source.AppendLine($"        await using var executor = {executorFactory}.CreateExecutor();");
        source.AppendLine($"        var executionContext = {executionContext};");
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
        WriteCall(source, crumb);

        if (crumb.OutputType is not null)
        {
            source.AppendLine();
            source.AppendLine("        return output;");
        }
    }

    private static void WriteCall(StringBuilder source, CrumbModel crumb)
    {
        var call = $"instance.{GeneratedCode.Identifier(crumb.Method)}({GeneratedCode.Argument(crumb)})";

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
            // Such a crumb blocks while it waits for a call, so it runs on a thread of the pool. On the turn of an Orleans
            // grain it would wait forever, because Orleans needs that turn to send the call and to give the answer back.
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
}
