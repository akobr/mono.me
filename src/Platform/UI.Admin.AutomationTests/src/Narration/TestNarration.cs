using System.IO.Abstractions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace _42.Platform.UI.Admin.AutomationTests.Narration;

// The tests of Tests/ and their narration, read from the source (Roslyn's syntax, no compilation): each [Test] method
// with the [TestCase] ids of the method or its class, its area (the folder below Tests/) and its Step(…) calls in order:
// Step(n, "title") with the case step n, or Step("title").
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
            var area = relative.Contains('/', StringComparison.Ordinal) ? relative[..relative.IndexOf('/', StringComparison.Ordinal)] : string.Empty;
            var root = CSharpSyntaxTree.ParseText(fileSystem.File.ReadAllText(file), path: file).GetCompilationUnitRoot();
            foreach (var type in root.DescendantNodes().OfType<ClassDeclarationSyntax>())
            {
                var classCases = CaseIds(type.AttributeLists);
                foreach (var method in type.Members.OfType<MethodDeclarationSyntax>().Where(HasTest))
                {
                    var cases = CaseIds(method.AttributeLists);
                    tests.Add(new NarratedTest(
                        relative,
                        method.GetLocation().GetLineSpan().StartLinePosition.Line + 1,
                        area,
                        type.Identifier.Text,
                        method.Identifier.Text,
                        cases.Count > 0 ? cases : classCases,
                        Steps(method)));
                }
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
