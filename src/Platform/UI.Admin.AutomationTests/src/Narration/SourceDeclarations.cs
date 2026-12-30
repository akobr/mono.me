using System.Security.Cryptography;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace _42.Platform.UI.Admin.AutomationTests.Narration;

// The declarations of C# sources, read with Roslyn's syntax and no compilation, for the recording selector: which ones a
// change touched (Changed), and the key by which the source graph (SourceGraph) knows each of them.
// - The key is "<Type>.<Member>" ("<Outer>.<Inner>.<Member>" for a nested type), without a namespace or a file, so a
//   declaration that only moves keeps its key: a method, a property, an event and each variable of a field by its name,
//   an indexer as "this[]", a member of an extension(…) block without the block. The type itself, "<Type>", holds its
//   header (attributes, type parameters, constraints, primary parameters, base list, and the receiver of its extension
//   blocks), its constructors, its destructor, its operators and conversions (a use names the type, not the member); an
//   enum with its members and a delegate are one declaration each.
// - The hash covers the texts of the tokens, so comments and layout do not count, without public, internal, protected and
//   private: a move into a shared project makes types public and changes nothing a recording shows. In a token's text,
//   "\r\n" is "\n", so a literal over several lines hashes the same in a checkout with CRLF and in git's text. Overloads
//   and the parts of a partial type share their key; the parts are hashed in ordinal order, so the order of the files
//   and of the members does not count. Nor does [NoInputModel("…")] (Counts).
// Two types of one name in two namespaces share a key, and a change of one counts for both.
public static class SourceDeclarations
{
    // Each declaration of a file: its key and the syntax that belongs to it.
    public static IEnumerable<(string Key, SyntaxNode Part)> Of(SyntaxNode root)
    {
        ArgumentNullException.ThrowIfNull(root);

        foreach (var node in root.DescendantNodes())
        {
            switch (node)
            {
                case ExtensionBlockDeclarationSyntax extension:
                    if (KeyOf(extension) is { } owner)
                    {
                        foreach (var part in HeaderOf(extension))
                        {
                            yield return (owner, part);
                        }
                    }

                    break;
                case TypeDeclarationSyntax type:
                    foreach (var part in HeaderOf(type).Concat(type.AttributeLists))
                    {
                        yield return (KeyOf(type)!, part);
                    }

                    break;
                case EnumDeclarationSyntax or DelegateDeclarationSyntax:
                    yield return (KeyOf(node)!, node);
                    break;
                case BaseFieldDeclarationSyntax field:
                    foreach (var variable in field.Declaration.Variables)
                    {
                        yield return (KeyOf(variable)!, field);
                    }

                    break;
                case EnumMemberDeclarationSyntax or BaseNamespaceDeclarationSyntax or GlobalStatementSyntax:
                    break;
                case MemberDeclarationSyntax member when KeyOf(member) is { } key:
                    yield return (key, member);
                    break;
            }
        }
    }

    // The key of the declaration that holds the node; null outside a type.
    public static string? KeyOf(SyntaxNode? node)
    {
        for (; node is not null; node = node.Parent)
        {
            var key = node switch
            {
                ExtensionBlockDeclarationSyntax => null,
                BaseTypeDeclarationSyntax or DelegateDeclarationSyntax => TypeOf(node),
                ConstructorDeclarationSyntax or DestructorDeclarationSyntax or OperatorDeclarationSyntax or ConversionOperatorDeclarationSyntax => TypeOf(node.Parent),
                MethodDeclarationSyntax method => Member(node, method.Identifier),
                PropertyDeclarationSyntax property => Member(node, property.Identifier),
                EventDeclarationSyntax @event => Member(node, @event.Identifier),
                IndexerDeclarationSyntax => Member(node, "this[]"),
                VariableDeclaratorSyntax { Parent.Parent: BaseFieldDeclarationSyntax field } variable => Member(field, variable.Identifier),
                _ => null,
            };

            if (key is not null)
            {
                return key;
            }
        }

        return null;
    }

    // sha256 of each declaration, by key, over all the sources together.
    public static IReadOnlyDictionary<string, string> Hashes(IEnumerable<string> sources)
    {
        ArgumentNullException.ThrowIfNull(sources);

        return sources
            .SelectMany(source => Of(CSharpSyntaxTree.ParseText(source).GetRoot()))
            .GroupBy(declaration => declaration.Key, StringComparer.Ordinal)
            .ToDictionary(
                group => group.Key,
                group => Hash(string.Join('\n', group.Select(declaration => Tokens(declaration.Part)).Order(StringComparer.Ordinal))),
                StringComparer.Ordinal);
    }

    // The keys that are new, removed or different, in ordinal order.
    public static IReadOnlyList<string> Changed(IEnumerable<string> before, IEnumerable<string> after)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);

        var old = Hashes(before);
        var current = Hashes(after);
        var changed = old.Keys.Union(current.Keys)
            .Where(key => !(old.TryGetValue(key, out var was) && current.TryGetValue(key, out var now) && was == now))
            .Order(StringComparer.Ordinal);
        return [.. changed];
    }

    // The text of a token with "\r\n" as "\n": a literal over several lines is the same text in a checkout with CRLF and
    // in the text git gives (TestNarration's hash of a test reads tokens so too).
    internal static string TextOf(SyntaxToken token)
    {
        return token.Text.Replace("\r\n", "\n", StringComparison.Ordinal);
    }

    // Whether a recording depends on the node, so the hashes and the source graph read it: not on [NoInputModel("…")], the
    // reason why a test has no input model, which changes nothing the test does.
    internal static bool Counts(SyntaxNode node)
    {
        return node switch
        {
            AttributeSyntax { Name: var name } => (name is QualifiedNameSyntax qualified ? qualified.Right : name) is not IdentifierNameSyntax { Identifier.ValueText: "NoInputModel" or "NoInputModelAttribute" },
            AttributeListSyntax list => list.Attributes.Any(Counts),
            _ => true,
        };
    }

    // The tokens of the node that a recording depends on (Counts). [TestCase(1), NoInputModel("…")] has those of
    // [TestCase(1)]: the comma goes with the attribute.
    internal static IEnumerable<SyntaxToken> TokensOf(SyntaxNode node)
    {
        return node.DescendantTokens(Counts).Where(token => !token.IsKind(SyntaxKind.CommaToken) || token.Parent is not AttributeListSyntax list || Separates(list.Attributes, token));
    }

    // Whether the comma stands between two attributes that count: behind one of them, with another one after it.
    private static bool Separates(SeparatedSyntaxList<AttributeSyntax> attributes, SyntaxToken comma)
    {
        var before = attributes.GetSeparators().TakeWhile(separator => separator != comma).Count();
        return Counts(attributes[before]) && attributes.Skip(before + 1).Any(Counts);
    }

    // The parts of a type's header without its attributes; an extension block's receiver and its type parameters.
    private static IEnumerable<SyntaxNode> HeaderOf(TypeDeclarationSyntax type)
    {
        return new SyntaxNode?[] { type.TypeParameterList, type.ParameterList, type.BaseList }
            .Concat(type.ConstraintClauses)
            .OfType<SyntaxNode>();
    }

    private static string Tokens(SyntaxNode node)
    {
        return string.Join(' ', TokensOf(node)
            .Where(token => !token.IsKind(SyntaxKind.PublicKeyword) && !token.IsKind(SyntaxKind.InternalKeyword) && !token.IsKind(SyntaxKind.ProtectedKeyword) && !token.IsKind(SyntaxKind.PrivateKeyword))
            .Select(TextOf));
    }

    private static string Hash(string text)
    {
        return "sha256:" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }

    private static string Member(SyntaxNode member, SyntaxToken identifier)
    {
        return Member(member, identifier.ValueText);
    }

    private static string Member(SyntaxNode member, string name)
    {
        return $"{TypeOf(member.Parent)}.{name}";
    }

    // "<Outer>.<Inner>" of the types that hold the node, the node too, without extension blocks.
    private static string TypeOf(SyntaxNode? node)
    {
        var names = new List<string>();
        for (; node is not null; node = node.Parent)
        {
            switch (node)
            {
                case ExtensionBlockDeclarationSyntax:
                    break;
                case BaseTypeDeclarationSyntax type:
                    names.Add(type.Identifier.ValueText);
                    break;
                case DelegateDeclarationSyntax @delegate:
                    names.Add(@delegate.Identifier.ValueText);
                    break;
            }
        }

        names.Reverse();
        return string.Join('.', names);
    }
}
