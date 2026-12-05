using System.Globalization;
using System.IO.Abstractions;
using System.Security.Cryptography;
using System.Text;
using _42.Testing.UI.Automation.Reporting.Testiny;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace _42.Platform.UI.Admin.AutomationTests.Narration;

// The tests of Tests/ and their narration, read from the source (Roslyn's syntax, no compilation): each [Test] method
// with the [TestCase] ids of the method and its class (as the runtime links them: both, once each; a Testiny id in its
// canonical form, so "TC-2" is "2"), its area (the folder below Tests/), its Step(…) calls in order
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
                    [.. cases.Concat(classCases).Distinct(StringComparer.Ordinal)],
                    Steps(method, type))
                {
                    SourceHash = SourceHashOf(method, type),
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
            .SelectMany(member => NamesOf(member).Select(name => (Name: name, Member: member)))
            .GroupBy(item => item.Name, StringComparer.Ordinal)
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

    // The names a member declares: one, or each variable of a field or event field ("private string a, b;").
    private static IEnumerable<string> NamesOf(MemberDeclarationSyntax member)
    {
        return member switch
        {
            MethodDeclarationSyntax method => [method.Identifier.Text],
            PropertyDeclarationSyntax property => [property.Identifier.Text],
            BaseFieldDeclarationSyntax field => field.Declaration.Variables.Select(variable => variable.Identifier.Text),
            ConstructorDeclarationSyntax constructor => [constructor.Identifier.Text],
            EventDeclarationSyntax @event => [@event.Identifier.Text],
            IndexerDeclarationSyntax => ["this[]"],
            _ => [],
        };
    }

    // The hash of a test: its method's tokens, and the [TestCase] and [PhoneOnly] attributes of its class when it has
    // any, as they change what the test records; a class without them keeps the method's hash.
    private static string SourceHashOf(MethodDeclarationSyntax method, ClassDeclarationSyntax type)
    {
        var classAttributes = type.AttributeLists.SelectMany(list => list.Attributes)
            .Where(attribute => Name(attribute) is "TestCase" or "PhoneOnly")
            .Select(attribute => Tokens(attribute))
            .ToList();
        return classAttributes.Count == 0 ? HashOf(method) : Hash(string.Join('\n', classAttributes.Append(Tokens(method))));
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
            .Select(id => TestinyCaseIds.TryParse(id, out var number) ? number.ToString(CultureInfo.InvariantCulture) : id!.Trim())
            .ToList();
    }

    // The Step(…) calls of the method's body, in the order of the source. A call whose first argument is a number, or whose
    // second argument is a text (so the first is its number), is numbered; its number is resolved from a literal or a
    // constant of the method or its class, and marked unresolved otherwise.
    private static List<NarratedStep> Steps(MethodDeclarationSyntax method, ClassDeclarationSyntax type)
    {
        var constants = Constants(type.Members.OfType<FieldDeclarationSyntax>().Where(field => field.Modifiers.Any(SyntaxKind.ConstKeyword)).Select(field => field.Declaration))
            .Concat(Constants(method.DescendantNodes().OfType<LocalDeclarationStatementSyntax>().Where(local => local.IsConst).Select(local => local.Declaration)))
            .GroupBy(item => item.Name)
            .ToDictionary(group => group.Key, group => group.Last().Value, StringComparer.Ordinal);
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
            else if (arguments.Count >= 2 && arguments[1].Expression is LiteralExpressionSyntax { Token.Value: string } or InterpolatedStringExpressionSyntax)
            {
                var resolved = arguments[0].Expression is IdentifierNameSyntax name && constants.TryGetValue(name.Identifier.Text, out var constant) ? constant : (int?)null;
                steps.Add(new NarratedStep(resolved, Text(arguments[1].Expression), line, Unresolved: resolved is null));
            }
            else
            {
                steps.Add(new NarratedStep(null, Text(arguments[0].Expression), line));
            }
        }

        return steps;
    }

    private static IEnumerable<(string Name, int Value)> Constants(IEnumerable<VariableDeclarationSyntax> declarations)
    {
        return declarations.SelectMany(declaration => declaration.Variables)
            .Where(variable => variable.Initializer?.Value is LiteralExpressionSyntax { Token.Value: int })
            .Select(variable => (variable.Identifier.Text, (int)((LiteralExpressionSyntax)variable.Initializer!.Value).Token.Value!));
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
