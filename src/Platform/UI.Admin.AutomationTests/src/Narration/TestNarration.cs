using System.IO.Abstractions;
using System.Security.Cryptography;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace _42.Platform.UI.Admin.AutomationTests.Narration;

// The tests of Tests/ and their narration, read from the source (Roslyn's syntax, no compilation): each [Test] method
// with the [TestCase] ids of the method or its class, its area (the folder below Tests/), its Step(…) calls in order
// (Step(n, "title") with the case step n, or Step("title")), whether it runs on the phone layout only ([PhoneOnly] on it
// or its class), the identifiers it uses, and the hash of its tokens: its source without whitespace and comments, so a
// change of a comment or of the layout keeps the hash.
public static class TestNarration
{
    public static IReadOnlyList<NarratedTest> Read(IFileSystem fileSystem, string testsFolder)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentException.ThrowIfNullOrWhiteSpace(testsFolder);

        var tests = new List<NarratedTest>();
        foreach (var file in fileSystem.Directory.EnumerateFiles(testsFolder, "*.cs", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            var relative = fileSystem.Path.GetRelativePath(testsFolder, file).Replace('\\', '/');
            tests.AddRange(Parse(relative, fileSystem.File.ReadAllText(file)));
        }

        return tests;
    }

    // The tests of one file of Tests/; relative is its path below Tests/ ("Annotations/AnnotationBulkCreateTests.cs").
    public static IReadOnlyList<NarratedTest> Parse(string relative, string source)
    {
        ArgumentNullException.ThrowIfNull(relative);
        ArgumentNullException.ThrowIfNull(source);

        var area = relative.Contains('/', StringComparison.Ordinal) ? relative[..relative.IndexOf('/', StringComparison.Ordinal)] : string.Empty;
        var root = CSharpSyntaxTree.ParseText(source).GetCompilationUnitRoot();
        var tests = new List<NarratedTest>();
        foreach (var type in root.DescendantNodes().OfType<ClassDeclarationSyntax>())
        {
            var classCases = CaseIds(type.AttributeLists);
            var classPhone = HasAttribute(type.AttributeLists, "PhoneOnly");
            foreach (var method in type.Members.OfType<MethodDeclarationSyntax>().Where(method => HasAttribute(method.AttributeLists, "Test")))
            {
                var cases = CaseIds(method.AttributeLists);
                tests.Add(new NarratedTest(
                    relative,
                    method.GetLocation().GetLineSpan().StartLinePosition.Line + 1,
                    area,
                    type.Identifier.Text,
                    method.Identifier.Text,
                    cases.Count > 0 ? cases : classCases,
                    Steps(method))
                {
                    SourceHash = HashOf(method),
                    Phone = classPhone || HasAttribute(method.AttributeLists, "PhoneOnly"),
                    Identifiers = method.DescendantTokens().Where(token => token.IsKind(SyntaxKind.IdentifierToken)).Select(token => token.ValueText).ToHashSet(StringComparer.Ordinal),
                });
            }
        }

        return tests;
    }

    // The members of a file outside Tests/ (page objects, helpers) by their name, with the hash of each member's tokens;
    // members of one name (overloads, partial types) share one hash of all of them.
    public static IReadOnlyDictionary<string, string> MemberHashes(string source)
    {
        ArgumentNullException.ThrowIfNull(source);

        var root = CSharpSyntaxTree.ParseText(source).GetCompilationUnitRoot();
        return root.DescendantNodes().OfType<MemberDeclarationSyntax>()
            .Where(member => member is not BaseNamespaceDeclarationSyntax and not TypeDeclarationSyntax)
            .Select(member => (Name: NameOf(member), Member: member))
            .Where(item => item.Name is not null)
            .GroupBy(item => item.Name!, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => Hash(string.Join('\n', group.Select(item => Tokens(item.Member)))), StringComparer.Ordinal);
    }

    // sha256:<hex> of the method's tokens, attributes included.
    public static string HashOf(MethodDeclarationSyntax method)
    {
        ArgumentNullException.ThrowIfNull(method);
        return Hash(Tokens(method));
    }

    private static string Tokens(SyntaxNode node)
    {
        return string.Join(' ', node.DescendantTokens().Select(token => token.Text));
    }

    private static string Hash(string text)
    {
        return "sha256:" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }

    private static string? NameOf(MemberDeclarationSyntax member)
    {
        return member switch
        {
            MethodDeclarationSyntax method => method.Identifier.Text,
            PropertyDeclarationSyntax property => property.Identifier.Text,
            FieldDeclarationSyntax field => field.Declaration.Variables.FirstOrDefault()?.Identifier.Text,
            ConstructorDeclarationSyntax constructor => constructor.Identifier.Text,
            EventDeclarationSyntax @event => @event.Identifier.Text,
            IndexerDeclarationSyntax => "this[]",
            _ => null,
        };
    }

    private static bool HasAttribute(SyntaxList<AttributeListSyntax> lists, string name)
    {
        return lists.SelectMany(list => list.Attributes).Any(attribute => Name(attribute) == name);
    }

    private static List<string> CaseIds(SyntaxList<AttributeListSyntax> lists)
    {
        return lists.SelectMany(list => list.Attributes)
            .Where(attribute => Name(attribute) is "TestCase")
            .Select(attribute => attribute.ArgumentList?.Arguments.FirstOrDefault()?.Expression)
            .Select(expression => expression switch
            {
                LiteralExpressionSyntax literal => literal.Token.ValueText,
                _ => expression?.ToString(),
            })
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id!)
            .ToList();
    }

    // The Step(…) calls of the method's body, in the order of the source.
    private static List<NarratedStep> Steps(MethodDeclarationSyntax method)
    {
        var steps = new List<NarratedStep>();
        foreach (var invocation in method.DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            if (invocation.Expression is not IdentifierNameSyntax { Identifier.Text: "Step" } || invocation.ArgumentList.Arguments.Count == 0)
            {
                continue;
            }

            var arguments = invocation.ArgumentList.Arguments;
            var line = invocation.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
            if (arguments.Count >= 2 && arguments[0].Expression is LiteralExpressionSyntax { Token.Value: int number })
            {
                steps.Add(new NarratedStep(number, Text(arguments[1].Expression), line));
            }
            else
            {
                steps.Add(new NarratedStep(null, Text(arguments[0].Expression), line));
            }
        }

        return steps;
    }

    private static string Text(ExpressionSyntax expression)
    {
        return expression is LiteralExpressionSyntax literal ? literal.Token.ValueText : expression.ToString();
    }

    private static string Name(AttributeSyntax attribute)
    {
        var name = attribute.Name switch
        {
            QualifiedNameSyntax qualified => qualified.Right.Identifier.Text,
            SimpleNameSyntax simple => simple.Identifier.Text,
            _ => attribute.Name.ToString(),
        };

        return name.EndsWith("Attribute", StringComparison.Ordinal) ? name[..^"Attribute".Length] : name;
    }
}
