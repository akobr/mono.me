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
// with the case step n (a literal or a constant of the method or class), or Step("title").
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
                tests.Add(new NarratedTest(
                    relative,
                    method.GetLocation().GetLineSpan().StartLinePosition.Line + 1,
                    area,
                    type.Identifier.Text,
                    method.Identifier.Text,
                    [.. CaseIds(method.AttributeLists).Concat(classCases).Distinct(StringComparer.Ordinal)],
                    Steps(method, type)));
            }
        }

        return tests;
    }

    private static bool HasTest(MethodDeclarationSyntax method)
    {
        return method.AttributeLists.SelectMany(list => list.Attributes).Any(attribute => Name(attribute) is "Test");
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
