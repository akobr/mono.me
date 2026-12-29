using System.IO.Abstractions;
using System.Text.Json;
using System.Text.RegularExpressions;
using _42.Platform.UI.Admin.AutomationTests.Narration;
using _42.Testing.UI.Automation.Runtime.Scenarios;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace _42.Platform.UI.Admin.AutomationTests.Checks;

// The <placeholders> of the JSON models against the names that their tests give a value. Fill leaves a name that nobody
// set as it is and logs a warning (PlaceholderMap), so a misspelled <vlaue> is typed into the page and expected back from
// it, and the test passes without the run's value; a filter with one matches nothing, which some tests expect.
// A test that never calls Fill gives none a value, also not the framework's own.
// Reads the sources with Roslyn's syntax, no compilation: a name is known when the test's method calls
// Placeholders.Set("<name>", …) before its Fill(…), also with an interpolated name ($"c{number}" is any name that starts
// with c), or when the code of the test holds the same text in a string, as the test of the Markdown preview does with
// the raw HTML <b> of its model. The framework's own <run>, <base-url> and <user> are known. The target's <organization>,
// <project> and <view> are not: Fill replaces them too, but they name what every run shares, and a test that creates or
// deletes means a name of its own, such as <prj>.
// The other way round, an annotation key or an e-mail address without a placeholder is the same in every run: the test
// passes on the mock and in the first run against a deployed target, and finds what that run left in every later one. Only
// a [MockOnly] test may write one, because the mock's data ends with the page. A key of the values store looks like any
// other text, so the check cannot tell it.
public static partial class PlaceholderNamesCheck
{
    private const string Tests = "src/Platform/UI.Admin.AutomationTests/src/Tests";

    // The names that a scope gives a value before the test starts (TestScope.OwnPlaceholders).
    private static readonly string[] Own = ["run", "base-url", "user"];

    // The tests of the repository that holds the test assembly; null outside a repository, where they are not at hand.
    public static IReadOnlyList<string>? CheckRepository(IFileSystem fileSystem)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        if (NarrationTests.FindRepository(fileSystem) is not { } repository)
        {
            return null;
        }

        var problems = new List<string>();
        foreach (var file in fileSystem.Directory.EnumerateFiles(fileSystem.Path.Combine(repository, Tests), "*.cs", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            var folder = fileSystem.Path.GetDirectoryName(file)!;
            problems.AddRange(Problems(fileSystem.File.ReadAllText(file), className =>
            {
                var models = fileSystem.Path.Combine(folder, $"{className}.json");
                return fileSystem.File.Exists(models) ? fileSystem.File.ReadAllText(models) : null;
            }));
        }

        return problems;
    }

    // The tests of one source; models gives the text of <Class>.json by the class's name, or null without one. A file that
    // does not parse is a problem of ScenarioModelsCheck and throws here.
    public static IReadOnlyList<string> Problems(string source, Func<string, string?> models)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(models);

        var problems = new List<string>();
        foreach (var type in CSharpSyntaxTree.ParseText(source).GetCompilationUnitRoot().DescendantNodes().OfType<ClassDeclarationSyntax>())
        {
            var name = type.Identifier.ValueText;
            if (models(name) is not { } json)
            {
                continue;
            }

            var file = ScenarioModels.Parse(json, $"{name}.json");
            foreach (var method in type.Members.OfType<MethodDeclarationSyntax>())
            {
                var mockOnly = IsMockOnly(type) || IsMockOnly(method);
                var known = new Lazy<Func<string, bool>>(() => KnownBy(method));
                problems.AddRange(
                    from variant in file.VariantsOf(method.Identifier.ValueText)
                    from placeholder in PlaceholdersOf(variant.Model)
                    where !known.Value(placeholder)
                    select FillOf(method) is null
                        ? $"{variant.Source}: {variant.DisplayName}: <{placeholder}> gets no value, because the test never calls Fill; take the model of Fill."
                        : $"{variant.Source}: {variant.DisplayName}: <{placeholder}> gets no value; set it with Placeholders.Set(\"{placeholder}\", …) before Fill, or correct its name.");
                problems.AddRange(
                    from variant in file.VariantsOf(method.Identifier.ValueText)
                    where !mockOnly
                    from text in TextsOf(variant.Model)
                    where SameInEveryRun().IsMatch(text)
                    select $"{variant.Source}: {variant.DisplayName}: \"{text}\" is the same in every run, so the second run finds the data of the first; generate it and write a placeholder.");
            }
        }

        return problems;
    }

    private static IEnumerable<string> PlaceholdersOf(JsonElement model)
    {
        return TextsOf(model).SelectMany(text => Placeholder().Matches(text)).Select(match => match.Groups["name"].Value).Distinct(StringComparer.Ordinal);
    }

    // The strings and the property names of the model, the two that Fill fills.
    private static IEnumerable<string> TextsOf(JsonElement value)
    {
        return value.ValueKind switch
        {
            JsonValueKind.String => [value.GetString()!],
            JsonValueKind.Array => value.EnumerateArray().SelectMany(TextsOf),
            JsonValueKind.Object => value.EnumerateObject().SelectMany(property => TextsOf(property.Value).Prepend(property.Name)),
            _ => [],
        };
    }

    private static bool IsMockOnly(MemberDeclarationSyntax member)
    {
        return member.AttributeLists.SelectMany(list => list.Attributes).Any(attribute => attribute.Name.ToString() == "MockOnly");
    }

    // Where the test fills its model the first time; null when it never does.
    private static int? FillOf(MethodDeclarationSyntax method)
    {
        return method.DescendantNodes().OfType<InvocationExpressionSyntax>().FirstOrDefault(call => call.Expression is IdentifierNameSyntax { Identifier.ValueText: "Fill" })?.SpanStart;
    }

    private static Func<string, bool> KnownBy(MethodDeclarationSyntax method)
    {
        var fill = FillOf(method);
        var names = method.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Where(call => call.SpanStart < fill && call.Expression.ToString() == "Placeholders.Set" && call.ArgumentList.Arguments.Count > 0)
            .Select(call => NamePattern(call.ArgumentList.Arguments[0].Expression))
            .ToList();
        var texts = method.DescendantTokens().Where(token => token.Value is string).Select(token => token.ValueText).ToList();
        return name => (fill is not null && Own.Contains(name, StringComparer.Ordinal)) || names.Any(pattern => Regex.IsMatch(name, $@"^{pattern}\z")) || texts.Any(text => text.Contains($"<{name}>", StringComparison.Ordinal));
    }

    // The names that the first argument of Placeholders.Set can be: the literal itself, or its fixed parts with anything
    // for each {…}; another expression, such as a constant, is not read, so its names are unknown.
    private static string NamePattern(ExpressionSyntax name)
    {
        return name switch
        {
            LiteralExpressionSyntax literal => Regex.Escape(literal.Token.ValueText),
            InterpolatedStringExpressionSyntax text => string.Concat(text.Contents.Select(part => part is InterpolatedStringTextSyntax fixedPart ? Regex.Escape(fixedPart.TextToken.ValueText) : ".+")),
            _ => "(?!)",
        };
    }

    // The placeholders as PlaceholderMap reads them.
    [GeneratedRegex("<(?<name>[A-Za-z][A-Za-z0-9-]*)>")]
    private static partial Regex Placeholder();

    // A whole text that is an annotation key or an e-mail address, without a placeholder in it.
    [GeneratedRegex(@"^(?:(?:rst|sbt|unt|usg|cnt|exe|uxe)\.[^<\s]+|[^<\s@]+@[^<\s@]+)\z")]
    private static partial Regex SameInEveryRun();
}
