using System.Globalization;
using System.IO.Abstractions;
using _42.Testing.UI.Automation.Reporting.Testiny;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace _42.Platform.UI.Admin.AutomationTests.Narration;

// The tests of Tests/ and their narration, read from the source (Roslyn's syntax, no compilation): each [Test] method
// with the [TestCase] ids of the method and its class (as the runtime links them: both, once each; a Testiny id in its
// canonical form, so "TC-2" is "2"), its area (the folder below Tests/) and its Step(…) calls in order: Step(n, "title")
// with the case step n (a literal or a constant in scope at the call), or Step("title"); a call in a lambda or a local
// function is not one of them.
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
            tests.AddRange(ReadSource(relative, fileSystem.File.ReadAllText(file)));
        }

        return tests;
    }

    // The tests of one file of Tests/, by its path relative to Tests/.
    internal static IReadOnlyList<NarratedTest> ReadSource(string relative, string source)
    {
        var tests = new List<NarratedTest>();
        var area = relative.Contains('/', StringComparison.Ordinal) ? relative[..relative.IndexOf('/', StringComparison.Ordinal)] : string.Empty;
        var root = CSharpSyntaxTree.ParseText(source, path: relative).GetCompilationUnitRoot();
        foreach (var type in root.DescendantNodes().OfType<ClassDeclarationSyntax>())
        {
            var classCases = CaseIds(type.AttributeLists);
            foreach (var method in type.Members.OfType<MethodDeclarationSyntax>().Where(HasTest))
            {
                var cases = CaseIds(method.AttributeLists).Concat(classCases).ToList();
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
                });
            }
        }

        return tests;
    }

    private static bool HasTest(MethodDeclarationSyntax method)
    {
        return method.AttributeLists.SelectMany(list => list.Attributes).Any(attribute => Name(attribute) is "Test");
    }

    // The [TestCase] ids, canonical; a blank one is kept as "" so the check can report it.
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
            .Select(id => string.IsNullOrWhiteSpace(id) ? string.Empty
                : TestinyCaseIds.TryParse(id, out var number) ? number.ToString(CultureInfo.InvariantCulture) : id.Trim())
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
            if (invocation.Expression is not IdentifierNameSyntax { Identifier.Text: "Step" } || invocation.ArgumentList.Arguments.Count == 0)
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
                IdentifierNameSyntax name => ConstantInScope(invocation, method, name.Identifier.Text) ?? (classConstants.TryGetValue(name.Identifier.Text, out var constant) ? (int?)constant : null),
                _ => null,
            };
            steps.Add(new NarratedStep(number, Text(arguments[1].Expression), line, Unresolved: number is null));
        }

        return steps;
    }

    // The value of a local constant visible at the call: declared before it in a block that encloses it, the nearest first.
    private static int? ConstantInScope(SyntaxNode call, MethodDeclarationSyntax method, string name)
    {
        for (var node = call.Parent; node is not null && node != method; node = node.Parent)
        {
            if (node is not BlockSyntax block)
            {
                continue;
            }

            var declared = Constants(block.Statements.OfType<LocalDeclarationStatementSyntax>()
                    .Where(local => local.IsConst && local.SpanStart < call.SpanStart)
                    .Select(local => local.Declaration))
                .Where(item => item.Name == name)
                .Select(item => (int?)item.Value)
                .LastOrDefault();
            if (declared is not null)
            {
                return declared;
            }
        }

        return null;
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
