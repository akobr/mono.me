using _42.Crumble.SourceGenerator.Validation;
using Microsoft.CodeAnalysis;

namespace _42.Crumble.SourceGenerator.Flow;

/// <summary>The crumb a call names, and the problem with the call. There can be both.</summary>
/// <param name="Key">The key of the crumb, or <see langword="null"/> when the call names none.</param>
/// <param name="Problem">What <see cref="FlowCallAnalyzer"/> reports, or <see langword="null"/>.</param>
/// <param name="Arguments">The arguments of the message of <paramref name="Problem"/>.</param>
internal readonly record struct FlowCallCheck(string? Key, DiagnosticDescriptor? Problem, string[] Arguments)
{
    public static FlowCallCheck Found(string key) => new(key, null, []);

    public static FlowCallCheck NotACrumb(string argument, string reason)
    {
        return new FlowCallCheck(null, CrumbDiagnostics.NotACrumb, [argument, reason]);
    }

    public static FlowCallCheck Mismatch(string key, string name, string crumb, string wanted)
    {
        return new FlowCallCheck(key, CrumbDiagnostics.CallMismatch, [name, crumb, wanted]);
    }
}
