using System.Collections.Immutable;
using _42.Crumble.SourceGenerator.Model;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace _42.Crumble.SourceGenerator.Validation;

/// <summary>A diagnostic as plain values, so a declaration can be cached without keeping a syntax tree alive.</summary>
internal sealed record CrumbProblem(string DescriptorId, string Path, TextSpan Span, LinePositionSpan LineSpan, EquatableArray<string> Arguments)
{
    public static CrumbProblem Create(DiagnosticDescriptor descriptor, Location location, params string[] arguments)
    {
        var span = location.GetLineSpan();
        return new CrumbProblem(
            descriptor.Id,
            span.Path,
            location.SourceSpan,
            span.Span,
            new EquatableArray<string>(arguments.ToImmutableArray()));
    }

    public Diagnostic ToDiagnostic()
    {
        return Diagnostic.Create(
            CrumbDiagnostics.Find(DescriptorId)!,
            Location.Create(Path, Span, LineSpan),
            Arguments.Cast<object?>().ToArray());
    }
}
