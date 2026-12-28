using System.IO.Abstractions;
using System.Security.Cryptography;
using System.Text;
using _42.Testing.UI.Automation.Runtime.Scenarios;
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
// class), and the hash of its tokens: its source without whitespace and comments, so a change of a comment or of the
// layout keeps the hash. A method with variants in the JSON models of its class (<Class>.json in the folder of the .cs,
// read by ScenarioModels.Parse as the tests read it) is one test per variant, with the variant's $case alone as its case
// when it has one (as the runtime links it, TestIdentityFactory.CasesOf), and a hash that also covers its model
// (ScenarioVariant.ModelHash) and its $case; a method without a key in the file is one test. A file that does not parse
// throws its ScenarioModelException, with every problem of the file.
public static class TestNarration
{
    // The tests of every .cs file below the folder, with the JSON models next to each file.
    public static IReadOnlyList<NarratedTest> Read(IFileSystem fileSystem, string testsFolder, Func<string, string?> normalizeCaseId)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentException.ThrowIfNullOrWhiteSpace(testsFolder);
        ArgumentNullException.ThrowIfNull(normalizeCaseId);

        var tests = new List<NarratedTest>();
        foreach (var file in fileSystem.Directory.EnumerateFiles(testsFolder, "*.cs", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            var relative = fileSystem.Path.GetRelativePath(testsFolder, file).Replace('\\', '/');
            var folder = fileSystem.Path.GetDirectoryName(file) ?? testsFolder;
            tests.AddRange(Parse(relative, fileSystem.File.ReadAllText(file), normalizeCaseId, className =>
            {
                var models = fileSystem.Path.Combine(folder, $"{className}.json");
                return fileSystem.File.Exists(models) ? fileSystem.File.ReadAllText(models) : null;
            }));
        }

        return tests;
    }

    // The tests of one file of Tests/; relative is its path below Tests/ ("Annotations/AnnotationBulkCreateTests.cs"),
    // normalizeCaseId gives a case id in the case system's canonical form, or null for an id the system does not read, and
    // models gives the text of <Class>.json in the folder of the file by the class's name (not the file's: a class may
    // have several files), or null without one.
    public static IReadOnlyList<NarratedTest> Parse(
        string relative,
        string source,
        Func<string, string?> normalizeCaseId,
        Func<string, string?>? models = null)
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
            var file = models?.Invoke(type.Identifier.ValueText) is { } json ? ScenarioModels.Parse(json, $"{type.Identifier.ValueText}.json") : null;
            foreach (var method in type.Members.OfType<MethodDeclarationSyntax>().Where(method => HasAttribute(method.AttributeLists, "Test")))
            {
                var cases = CaseIds(method.AttributeLists, normalizeCaseId).Concat(classCases).ToList();
                var text = SourceTextOf(method, type);
                var test = new NarratedTest(
                    relative,
                    method.GetLocation().GetLineSpan().StartLinePosition.Line + 1,
                    area,
                    type.Identifier.Text,
                    method.Identifier.Text,
                    [.. cases.Where(id => id.Length > 0).Distinct(StringComparer.Ordinal)],
                    Steps(method, type))
                {
                    BlankCases = cases.Count(id => id.Length == 0),
                    MethodHash = Hash(text),
                    SourceHash = Hash(text),
                    Phone = classPhone || HasAttribute(method.AttributeLists, "PhoneOnly"),
                };

                var variants = file?.VariantsOf(method.Identifier.ValueText) ?? [];
                if (variants.Count == 0)
                {
                    tests.Add(test);
                    continue;
                }

                foreach (var variant in variants)
                {
                    // The $case alone, canonical like a [TestCase]; else the links of the method and the class.
                    var link = variant.Case is { } own ? Canonical(own.Id, normalizeCaseId) : null;
                    tests.Add(test with
                    {
                        Cases = link is null ? test.Cases : [link],
                        Variant = variant.Name,
                        Skipped = variant.Skip is not null,
                        SourceHash = Hash($"{text}\nmodel {variant.ModelHash}{(link is null ? string.Empty : $"\ncase {link}")}"),
                    });
                }
            }
        }

        return tests;
    }

    // sha256:<hex> of the method's tokens, attributes included but [NoInputModel("…")].
    public static string HashOf(MethodDeclarationSyntax method)
    {
        ArgumentNullException.ThrowIfNull(method);
        return Hash(Tokens(method));
    }

    // The texts of the node's tokens, "\r\n" as "\n" (SourceDeclarations.TextOf), without [NoInputModel("…")]
    // (SourceDeclarations.Counts).
    private static string Tokens(SyntaxNode node)
    {
        return string.Join(' ', node.DescendantTokens(SourceDeclarations.Counts).Select(SourceDeclarations.TextOf));
    }

    private static string Hash(string text)
    {
        return "sha256:" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }

    // The hashed text of a test: its method's tokens, after the [TestCase] and [PhoneOnly] attributes of its class and the
    // class's constants the method uses (e.g. the number of a step), as they change what the test records; a test without
    // any of them has the method's hash (HashOf).
    private static string SourceTextOf(MethodDeclarationSyntax method, ClassDeclarationSyntax type)
    {
        var context = type.AttributeLists.SelectMany(list => list.Attributes)
            .Where(attribute => Name(attribute) is "TestCase" or "PhoneOnly")
            .Select(attribute => Tokens(attribute))
            .Concat(UsedConstants(method, type).Select(field => Tokens(field)))
            .ToList();
        return context.Count == 0 ? Tokens(method) : string.Join('\n', context.Append(Tokens(method)));
    }

    private static string? Canonical(string id, Func<string, string?> normalizeCaseId)
    {
        return string.IsNullOrWhiteSpace(id) ? null : normalizeCaseId(id) ?? id.Trim();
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
        return node.DescendantTokens(SourceDeclarations.Counts).Where(token => token.IsKind(SyntaxKind.IdentifierToken)).Select(token => token.ValueText).ToHashSet(StringComparer.Ordinal);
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
            .Select(id => id is null ? string.Empty : Canonical(id, normalizeCaseId) ?? string.Empty)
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
