using System.Collections.Immutable;
using System.Text;
using _42.Crumble.SourceGenerator.Emit;
using Microsoft.CodeAnalysis;

namespace _42.Crumble.SourceGenerator.Flow;

/// <summary>
/// Writes the methods the compiler calls instead of the ones that take a delegate. They are as generic as those, so no
/// type of the user is written, and they use nothing of Orleans.
/// </summary>
internal static class FlowInterceptorEmitter
{
    public const string HintName = "FlowClientInterceptors.g.cs";

    /// <summary>The targets file adds the same namespace to <c>InterceptorsNamespaces</c>.</summary>
    public const string Namespace = "_42.Crumble.Generated";

    private const string RefusedPrefix = "Refused_";

    /// <summary>
    /// Whether an interceptor stands for a call that the generator has reported. <see cref="FlowCallAnalyzer"/> cannot
    /// tell that in another way, because the generator does not see all the code that the analyzer sees.
    /// </summary>
    public static bool IsRefused(IMethodSymbol interceptor) => interceptor.Name.StartsWith(RefusedPrefix, StringComparison.Ordinal);

    public static string? Emit(ImmutableArray<FlowCallModel> calls)
    {
        var groups = calls
            .GroupBy(static call => (call.Form, Key: call.Problem is null ? call.Key : null))
            .OrderBy(static group => group.Key.Key, StringComparer.Ordinal)
            .ThenBy(static group => group.Key.Form.Signature(group.Key.Form.Method), StringComparer.Ordinal)
            .ToArray();

        if (groups.Length < 1)
        {
            return null;
        }

        var source = new StringBuilder();
        source.AppendLine(GeneratedCode.Header);
        source.AppendLine("namespace System.Runtime.CompilerServices");
        source.AppendLine("{");

        // the compiler reads it from the source, so it needs not be written into the assembly
        source.AppendLine("    [global::System.Diagnostics.Conditional(\"CRUMBLE_KEEP_INTERCEPTS_LOCATION\")]");
        source.AppendLine("    [global::System.AttributeUsage(global::System.AttributeTargets.Method, AllowMultiple = true)]");
        source.AppendLine("    file sealed class InterceptsLocationAttribute : global::System.Attribute");
        source.AppendLine("    {");
        source.AppendLine("        public InterceptsLocationAttribute(int version, string data)");
        source.AppendLine("        {");
        source.AppendLine("        }");
        source.AppendLine("    }");
        source.AppendLine("}");
        source.AppendLine();
        source.AppendLine($"namespace {Namespace}");
        source.AppendLine("{");
        source.AppendLine($"    {GeneratedCode.Attribute}");
        source.AppendLine("    file static class FlowClientInterceptors");
        source.AppendLine("    {");

        for (var index = 0; index < groups.Length; index++)
        {
            var (form, key) = groups[index].Key;

            foreach (var (version, data) in groups[index]
                         .Select(static call => (call.LocationVersion, call.LocationData))
                         .OrderBy(static location => location.LocationData, StringComparer.Ordinal))
            {
                source.AppendLine($"        [global::System.Runtime.CompilerServices.InterceptsLocation({version}, {GeneratedCode.Literal(data)})]");
            }

            source.AppendLine($"        {form.Signature($"{(key is null ? RefusedPrefix : string.Empty)}{form.Method}_{index}")}");
            source.AppendLine("        {");
            source.AppendLine(key is null
                ? "            throw new global::System.NotSupportedException(\"The build reported with a CRUMB error why this call of a crumb cannot be replaced.\");"
                : $"            return {form.CallByKey(key)};");
            source.AppendLine("        }");
            source.AppendLine();
        }

        source.AppendLine("    }");
        source.AppendLine("}");
        return source.ToString();
    }
}
