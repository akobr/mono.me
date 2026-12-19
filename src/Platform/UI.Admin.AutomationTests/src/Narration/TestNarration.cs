using System.IO.Abstractions;
using System.Security.Cryptography;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace _42.Platform.UI.Admin.AutomationTests.Narration;

// The tests of Tests/ and their narration, read from the source (Roslyn's syntax, no compilation): each [Test] method
// with the [TestCase] ids of the method and its class (as the runtime links them: both, once each; each id in the
// canonical form of the case system, its CanonicalCaseId, so Testiny's "TC-2" is "2" and repository mode's alias 491
// the id of its case, and an id the system does not read as written, trimmed), its area (the folder below Tests/), its Step(…) calls in order
// (Step(n, "title") with the case step n, a literal or a constant in scope at the call, or Step("title"); a call in a
// lambda or a local function is not one of them), whether it runs on the phone layout only ([PhoneOnly] on it or its
// class), the identifiers it uses, and the hash of its tokens: its source without whitespace and comments, so a change
// of a comment or of the layout keeps the hash.
public static class TestNarration
{
    public static IReadOnlyList<NarratedTest> Read(IFileSystem fileSystem, string testsFolder, Func<string, string?> normalizeCaseId)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentException.ThrowIfNullOrWhiteSpace(testsFolder);
        ArgumentNullException.ThrowIfNull(normalizeCaseId);

        var tests = new List<NarratedTest>();
        foreach (var file in fileSystem.Directory.EnumerateFiles(testsFolder, "*.cs", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            var relative = fileSystem.Path.GetRelativePath(testsFolder, file).Replace('\\', '/');
            tests.AddRange(Parse(relative, fileSystem.File.ReadAllText(file), normalizeCaseId));
        }

        return tests;
    }

    // The tests of one file of Tests/; relative is its path below Tests/ ("Annotations/AnnotationBulkCreateTests.cs"), and
    // normalizeCaseId gives a case id in the case system's canonical form, or null for an id the system does not read.
    public static IReadOnlyList<NarratedTest> Parse(string relative, string source, Func<string, string?> normalizeCaseId)
    {
        ArgumentNullException.ThrowIfNull(relative);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(normalizeCaseId);

        var area = relative.Contains('/', StringComparison.Ordinal) ? relative[..relative.IndexOf('/', StringComparison.Ordinal)] : string.Empty;
        var root = CSharpSyntaxTree.ParseText(source).GetCompilationUnitRoot();
        var tests = new List<NarratedTest>();
        foreach (var type in root.DescendantNodes().OfType<ClassDeclarationSyntax>())
        {
            var classCases = CaseIds(type.AttributeLists, normalizeCaseId);
            var classPhone = HasAttribute(type.AttributeLists, "PhoneOnly");
            foreach (var method in type.Members.OfType<MethodDeclarationSyntax>().Where(method => HasAttribute(method.AttributeLists, "Test")))
            {
                var cases = CaseIds(method.AttributeLists, normalizeCaseId).Concat(classCases).ToList();
                tests.Add(new NarratedTest(
                    relative,
                    method.GetLocation().GetLineSpan().StartLinePosition.Line + 1,
                    area,
                    type.Identifier.Text,
                    method.Identifier.Text,
                    [.. cases.Where(id => id.Length > 0).Distinct(StringComparer.Ordinal)],
                    Steps(method, type))
                {
                    BlankCases = cases.Count(id => id.Length == 0),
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
            MethodDeclarationSyntax method => [method.Identifier.ValueText],
            PropertyDeclarationSyntax property => [property.Identifier.ValueText],
            BaseFieldDeclarationSyntax field => field.Declaration.Variables.Select(variable => variable.Identifier.ValueText),
            ConstructorDeclarationSyntax constructor => [constructor.Identifier.ValueText],
            EventDeclarationSyntax @event => [@event.Identifier.ValueText],
            IndexerDeclarationSyntax => ["this[]"],
            _ => [],
        };
    }

    // The hash of a test: its method's tokens, with the [TestCase] and [PhoneOnly] attributes of its class and the
    // class's constants the method uses (e.g. the number of a step), as they change what the test records; a test without
    // any of them keeps the method's hash.
    private static string SourceHashOf(MethodDeclarationSyntax method, ClassDeclarationSyntax type)
    {
        var context = type.AttributeLists.SelectMany(list => list.Attributes)
            .Where(attribute => Name(attribute) is "TestCase" or "PhoneOnly")
            .Select(attribute => Tokens(attribute))
            .Concat(UsedConstants(method, type).Select(field => Tokens(field)))
            .ToList();
        return context.Count == 0 ? HashOf(method) : Hash(string.Join('\n', context.Append(Tokens(method))));
    }

    // The class's constants the method uses, and the constants those use in turn (Title = Prefix + "…"), in source order.
    private static IEnumerable<FieldDeclarationSyntax> UsedConstants(MethodDeclarationSyntax method, ClassDeclarationSyntax type)
    {
        var used = Identifiers(method);
        var remaining = type.Members.OfType<FieldDeclarationSyntax>().Where(field => field.Modifiers.Any(SyntaxKind.ConstKeyword)).ToList();
        var included = new List<FieldDeclarationSyntax>();
        for (var found = true; found;)
        {
            var next = remaining.Where(field => field.Declaration.Variables.Any(variable => used.Contains(variable.Identifier.ValueText))).ToList();
            found = next.Count > 0;
            foreach (var field in next)
            {
                remaining.Remove(field);
                included.Add(field);
                used.UnionWith(Identifiers(field.Declaration));
            }
        }

        return included.OrderBy(field => field.SpanStart);
    }

    private static HashSet<string> Identifiers(SyntaxNode node)
    {
        return node.DescendantTokens().Where(token => token.IsKind(SyntaxKind.IdentifierToken)).Select(token => token.ValueText).ToHashSet(StringComparer.Ordinal);
    }

    private static bool HasAttribute(SyntaxList<AttributeListSyntax> lists, string name)
    {
        return lists.SelectMany(list => list.Attributes).Any(attribute => Name(attribute) == name);
    }

    // The [TestCase] ids, canonical; a blank one is kept as "" so the check can report it.
    private static List<string> CaseIds(SyntaxList<AttributeListSyntax> lists, Func<string, string?> normalizeCaseId)
    {
        return lists.SelectMany(list => list.Attributes)
            .Where(attribute => Name(attribute) is "TestCase")
            .Select(attribute => attribute.ArgumentList?.Arguments.FirstOrDefault()?.Expression)
            .Select(expression => expression switch
            {
                LiteralExpressionSyntax literal => literal.Token.ValueText,
                _ => expression?.ToString(),
            })
            .Select(id => string.IsNullOrWhiteSpace(id) ? string.Empty : normalizeCaseId(id) ?? id.Trim())
            .ToList();
    }

    // The Step(…) calls of the method's own body, in the order of the source; a call inside a lambda, an anonymous method
    // or a local function is not the test's step. A call with two arguments, Step(n, "title"), is numbered (as the
    // runtime's overload is): its number is a literal or a constant in scope at the call (the nearest enclosing block's,
    // then the class's), and it is marked unresolved otherwise. Step("title") is unnumbered.
    private static List<NarratedStep> Steps(MethodDeclarationSyntax method, ClassDeclarationSyntax type)
    {
        var classConstants = Constants(type.Members.OfType<FieldDeclarationSyntax>().Where(field => field.Modifiers.Any(SyntaxKind.ConstKeyword)).Select(field => field.Declaration))
            .GroupBy(item => item.Name)
            .ToDictionary(group => group.Key, group => group.Last().Value, StringComparer.Ordinal);
        var steps = new List<NarratedStep>();
        foreach (var invocation in method.DescendantNodes(node => node is not (AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax)).OfType<InvocationExpressionSyntax>())
        {
            if (!IsStep(invocation.Expression) || invocation.ArgumentList.Arguments.Count == 0)
            {
                continue;
            }

            var arguments = invocation.ArgumentList.Arguments;
            var line = invocation.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
            if (arguments.Count == 1)
            {
                steps.Add(new NarratedStep(null, Text(arguments[0].Expression), line));
                continue;
            }

            var number = arguments[0].Expression switch
            {
                LiteralExpressionSyntax { Token.Value: int literal } => literal,
                IdentifierNameSyntax name => LocalBinding(invocation, method, name.Identifier.ValueText) is { Found: true } local
                    ? local.Value
                    : classConstants.TryGetValue(name.Identifier.ValueText, out var constant) ? (int?)constant : null,
                _ => null,
            };
            steps.Add(new NarratedStep(number, Text(arguments[1].Expression), line, Unresolved: number is null));
        }

        return steps;
    }

    // Step(…) or this.Step(…): the narration methods of the test's base class.
    private static bool IsStep(ExpressionSyntax expression)
    {
        return expression is IdentifierNameSyntax { Identifier.ValueText: "Step" }
            or MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax, Name.Identifier.ValueText: "Step" };
    }

    // The nearest binding of a name at the call: a local declared before it in a block that encloses it (its value when
    // it is an int constant, else none: a variable hides the class's constant of that name), or a parameter of the
    // method (no value); not found when neither declares it, so the class's constant applies.
    private static (bool Found, int? Value) LocalBinding(SyntaxNode call, MethodDeclarationSyntax method, string name)
    {
        for (var node = call.Parent; node is not null && node != method; node = node.Parent)
        {
            if (node is not BlockSyntax block)
            {
                continue;
            }

            var declared = block.Statements.OfType<LocalDeclarationStatementSyntax>()
                .Where(local => local.SpanStart < call.SpanStart)
                .SelectMany(local => local.Declaration.Variables.Select(variable => (local.IsConst, Variable: variable)))
                .LastOrDefault(item => item.Variable.Identifier.ValueText == name);
            if (declared.Variable is not null)
            {
                return (true, declared.IsConst && declared.Variable.Initializer?.Value is LiteralExpressionSyntax { Token.Value: int value } ? value : null);
            }
        }

        return (method.ParameterList.Parameters.Any(parameter => parameter.Identifier.ValueText == name), null);
    }

    private static IEnumerable<(string Name, int Value)> Constants(IEnumerable<VariableDeclarationSyntax> declarations)
    {
        return declarations.SelectMany(declaration => declaration.Variables)
            .Where(variable => variable.Initializer?.Value is LiteralExpressionSyntax { Token.Value: int })
            .Select(variable => (variable.Identifier.ValueText, (int)((LiteralExpressionSyntax)variable.Initializer!.Value).Token.Value!));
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
