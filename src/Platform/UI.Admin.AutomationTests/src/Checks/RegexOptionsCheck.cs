using System.IO.Abstractions;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace _42.Platform.UI.Admin.AutomationTests.Checks;

// The regex options of the test code that Playwright refuses. Playwright for .NET turns a Regex (a locator's NameRegex
// or HasTextRegex, GetByText, Expect's ToHaveTextAsync or ToHaveURLAsync, …) into a JavaScript one and its options
// into flags: IgnoreCase into i, Multiline into m, Singleline into s, and Compiled does not matter. Every other option
// (CultureInvariant, ExplicitCapture, IgnorePatternWhitespace, NonBacktracking, RightToLeft, ECMAScript) throws
// "Unsupported RegularExpression flags", but only when the call runs: the build and every test that does not reach the
// call stay green (424-381: three date format tests). Any regex of the test code may end up in a locator or an
// assertion, so none uses another option; CultureInvariant changes nothing without IgnoreCase anyway.
// Reads the sources with Roslyn's syntax, no compilation: every RegexOptions.<name>, also in [GeneratedRegex(…)].
public static class RegexOptionsCheck
{
    // The options Playwright 1.63 takes (Microsoft.Playwright.Helpers.RegexOptionsExtensions.GetInlineFlags).
    public static readonly IReadOnlySet<string> PlaywrightOptions = new HashSet<string>(StringComparer.Ordinal)
    {
        nameof(RegexOptions.None),
        nameof(RegexOptions.IgnoreCase),
        nameof(RegexOptions.Multiline),
        nameof(RegexOptions.Singleline),
        nameof(RegexOptions.Compiled),
    };

    // The refused options of every .cs file below the folder (relative to the repository), without bin/ and obj/; each
    // File is the path from the repository, with '/'.
    public static IReadOnlyList<RefusedRegexOption> Read(IFileSystem fileSystem, string repository, string folder)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentException.ThrowIfNullOrWhiteSpace(repository);
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);

        var root = fileSystem.Path.Combine(repository, folder);
        var refused = new List<RefusedRegexOption>();
        foreach (var file in fileSystem.Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            var relative = fileSystem.Path.GetRelativePath(repository, file).Replace('\\', '/');
            if (IsBuildOutput(fileSystem.Path.GetRelativePath(root, file).Replace('\\', '/')))
            {
                continue;
            }

            refused.AddRange(Parse(relative, fileSystem.File.ReadAllText(file)));
        }

        return refused;
    }

    // The refused options of one source, in their order; file names them in the result.
    public static IReadOnlyList<RefusedRegexOption> Parse(string file, string source)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(source);

        var root = CSharpSyntaxTree.ParseText(source).GetCompilationUnitRoot();
        return root.DescendantNodes()
            .OfType<MemberAccessExpressionSyntax>()
            .Where(access => IsRegexOptions(access.Expression) && !PlaywrightOptions.Contains(access.Name.Identifier.Text))
            .Select(access => new RefusedRegexOption(file, access.GetLocation().GetLineSpan().StartLinePosition.Line + 1, access.Name.Identifier.Text))
            .ToList();
    }

    // RegexOptions, System.Text.RegularExpressions.RegexOptions or global::…RegexOptions.
    private static bool IsRegexOptions(ExpressionSyntax expression)
    {
        return expression switch
        {
            IdentifierNameSyntax name => name.Identifier.Text == nameof(RegexOptions),
            MemberAccessExpressionSyntax access => access.Name.Identifier.Text == nameof(RegexOptions),
            AliasQualifiedNameSyntax alias => alias.Name.Identifier.Text == nameof(RegexOptions),
            _ => false,
        };
    }

    // A file of bin/ or obj/ below the folder (the generated sources of a build).
    private static bool IsBuildOutput(string relative)
    {
        var first = relative.Split('/')[0];
        return first is "bin" or "obj";
    }
}
