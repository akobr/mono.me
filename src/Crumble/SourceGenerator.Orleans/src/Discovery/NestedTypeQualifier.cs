using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace _42.Crumble.SourceGenerator.Discovery;

/// <summary>
/// Writes types nested in a crumb class as <c>Class.Type</c>: the generated grains are outside of the class,
/// where the simple name written in the crumb's signature does not resolve.
/// </summary>
internal sealed class NestedTypeQualifier(string className, IReadOnlyCollection<string> nestedTypes) : CSharpSyntaxRewriter
{
    public override SyntaxNode? VisitIdentifierName(IdentifierNameSyntax node)
    {
        return nestedTypes.Contains(node.Identifier.Text)
            ? SyntaxFactory.ParseName($"{className}.{node.Identifier.Text}").WithTriviaFrom(node)
            : node;
    }

    public override SyntaxNode? VisitGenericName(GenericNameSyntax node)
    {
        var visited = (GenericNameSyntax)base.VisitGenericName(node)!;
        return nestedTypes.Contains(node.Identifier.Text)
            ? SyntaxFactory.QualifiedName(SyntaxFactory.IdentifierName(className), visited).WithTriviaFrom(node)
            : visited;
    }

    public override SyntaxNode? VisitQualifiedName(QualifiedNameSyntax node)
    {
        // only the leftmost part can refer to a nested type
        return node.WithLeft((NameSyntax)Visit(node.Left));
    }

    public override SyntaxNode? VisitAliasQualifiedName(AliasQualifiedNameSyntax node) => node;
}
