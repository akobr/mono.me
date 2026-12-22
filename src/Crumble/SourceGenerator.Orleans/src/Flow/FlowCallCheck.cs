using Microsoft.CodeAnalysis;

namespace _42.Crumble.SourceGenerator.Flow;

/// <summary>The crumb a call names, or the problem with the call.</summary>
internal readonly record struct FlowCallCheck(string? Key, DiagnosticDescriptor? Problem, string[] Arguments)
{
    public static FlowCallCheck Found(string key) => new(key, null, []);

    public static FlowCallCheck Failed(DiagnosticDescriptor problem, params string[] arguments) => new(null, problem, arguments);
}
