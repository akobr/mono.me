using System.Collections.Immutable;
using System.Text;
using _42.Crumble.SourceGenerator.Emit;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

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

    /// <summary>The key of the crumb that an interceptor calls. It is the only text in the body of the method.</summary>
    public static string? FindKey(IMethodSymbol interceptor, CancellationToken token)
    {
        return (interceptor.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax(token) as MethodDeclarationSyntax)
            ?.Body
            ?.DescendantTokens()
            .FirstOrDefault(static literal => literal.IsKind(SyntaxKind.StringLiteralToken))
            .ValueText;
    }

    public static string? Emit(ImmutableArray<FlowCallModel> calls)
    {
        var groups = calls
            .GroupBy(static call => (call.Form, call.Key))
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

            source.AppendLine($"        {form.Signature($"{form.Method}_{index}")}");
            source.AppendLine("        {");
            source.AppendLine($"            return {form.CallByKey(key)};");
            source.AppendLine("        }");
            source.AppendLine();
        }

        source.AppendLine("    }");
        source.AppendLine("}");
        return source.ToString();
    }
}
