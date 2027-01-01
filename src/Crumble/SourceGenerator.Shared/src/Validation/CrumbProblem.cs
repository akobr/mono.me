using _42.Crumble.SourceGenerator.Model;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace _42.Crumble.SourceGenerator.Validation;

/// <summary>
/// A diagnostic as plain values, so a declaration can be cached without keeping a syntax tree alive. The descriptor is one
/// too: it compares by its content and refers to no compilation.
/// </summary>
internal sealed record CrumbProblem(DiagnosticDescriptor Descriptor, string Path, TextSpan Span, LinePositionSpan LineSpan, EquatableArray<string> Arguments)
{
    public Diagnostic ToDiagnostic()
    {
        return Diagnostic.Create(
            Descriptor,
            Location.Create(Path, Span, LineSpan),
            Arguments.Cast<object?>().ToArray());
    }
}
