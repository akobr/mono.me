using _42.Crumble.SourceGenerator.Emit;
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
    public override SyntaxNode? VisitIdentifierName(IdentifierNameSyntax node) => Qualify(node, node);

    public override SyntaxNode? VisitGenericName(GenericNameSyntax node) => Qualify(node, VisitArguments(node));

    public override SyntaxNode? VisitQualifiedName(QualifiedNameSyntax node)
    {
        // only the leftmost part can refer to a nested type, but the type arguments of every part start a new name
        return node
            .WithLeft((NameSyntax)Visit(node.Left)!)
            .WithRight(VisitArguments(node.Right));
    }

    public override SyntaxNode? VisitAliasQualifiedName(AliasQualifiedNameSyntax node)
    {
        return node.WithName(VisitArguments(node.Name));
    }

    private NameSyntax Qualify(SimpleNameSyntax node, SimpleNameSyntax visited)
    {
        return nestedTypes.Contains(node.Identifier.ValueText)
            ? SyntaxFactory.QualifiedName(SyntaxFactory.IdentifierName(GeneratedCode.Identifier(className)), visited.WithoutLeadingTrivia())
                .WithTriviaFrom(node)
            : visited;
    }

    private SimpleNameSyntax VisitArguments(SimpleNameSyntax node)
    {
        return node is GenericNameSyntax generic
            ? generic.WithTypeArgumentList((TypeArgumentListSyntax)Visit(generic.TypeArgumentList)!)
            : node;
    }
}
