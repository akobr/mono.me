using System.IO.Abstractions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace _42.Platform.UI.Admin.AutomationTests.Checks;

// The calls of Step and StepAsync in a step class, which never narrates (decisions 9 and 10 of the tHolistic plan): the
// test calls Step(n, "…") with the number of the step in its own case, and then the step class, so a step class that a
// test of another case uses never gives it a wrong number. A step class is every type of a file below a folder named
// Steps (Automation.Shared's), and every type whose name ends in Steps, wherever it is (ConfigurationSteps of the admin
// suite). StepAsync counts too: TestScope.StepAsync is public, and the only narration that a class without a test engine
// can reach.
// Reads the sources with Roslyn's syntax, no compilation: every call of a method named Step or StepAsync, with or
// without a receiver (also a generic one and ?.), in a step class or a type nested in one. A comment, a string and a
// nameof(…) are no call. It does not see a call through a delegate, a method of another name that narrates, or code an
// #if leaves out.
public static class StepClassCheck
{
    // The names a step class never calls.
    public static readonly IReadOnlySet<string> NarratingMethods = new HashSet<string>(StringComparer.Ordinal) { "Step", "StepAsync" };

    // The folder whose types are step classes, and the end of the name of a step class elsewhere.
    private const string StepsFolder = "Steps";
    private const string StepClassSuffix = "Steps";

    // The calls of every .cs file below the folder (relative to the repository), without bin/ and obj/; each File is the
    // path from the repository, with '/'.
    public static IReadOnlyList<StepClassCall> Read(IFileSystem fileSystem, string repository, string folder)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentException.ThrowIfNullOrWhiteSpace(repository);
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);

        var root = fileSystem.Path.Combine(repository, folder);
        var calls = new List<StepClassCall>();
        foreach (var file in fileSystem.Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            if (IsBuildOutput(fileSystem.Path.GetRelativePath(root, file).Replace('\\', '/')))
            {
                continue;
            }

            var relative = fileSystem.Path.GetRelativePath(repository, file).Replace('\\', '/');
            calls.AddRange(Parse(relative, fileSystem.File.ReadAllText(file)));
        }

        return calls;
    }

    // The calls of one source, in their order; file names them in the result, and a folder Steps in it makes every type
    // of the source a step class.
    public static IReadOnlyList<StepClassCall> Parse(string file, string source)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(source);

        var inStepsFolder = IsBelowStepsFolder(file);
        var root = CSharpSyntaxTree.ParseText(source).GetCompilationUnitRoot();
        var calls = new List<StepClassCall>();
        foreach (var invocation in root.DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            if (NameOf(invocation.Expression) is not { } name
                || !NarratingMethods.Contains(name.Identifier.Text)
                || StepClassOf(invocation, inStepsFolder) is not { } stepClass)
            {
                continue;
            }

            calls.Add(new StepClassCall(file, Line(name), QualifiedName(stepClass), name.Identifier.Text));
        }

        return calls;
    }

    // The name a call calls: Step(…), Step<T>(…), receiver.Step(…) and receiver?.Step(…); null for anything else, such as
    // a call of a delegate's result.
    private static SimpleNameSyntax? NameOf(ExpressionSyntax expression)
    {
        return expression switch
        {
            SimpleNameSyntax name => name,
            MemberAccessExpressionSyntax access => access.Name,
            MemberBindingExpressionSyntax binding => binding.Name,
            _ => null,
        };
    }

    // The innermost type around the call that is a step class; null when none is.
    private static TypeDeclarationSyntax? StepClassOf(SyntaxNode node, bool inStepsFolder)
    {
        return node.Ancestors().OfType<TypeDeclarationSyntax>()
            .FirstOrDefault(type => inStepsFolder || type.Identifier.Text.EndsWith(StepClassSuffix, StringComparison.Ordinal));
    }

    // The type's name after the names of the types it is nested in.
    private static string QualifiedName(TypeDeclarationSyntax type)
    {
        var names = type.AncestorsAndSelf().OfType<TypeDeclarationSyntax>().Select(current => current.Identifier.Text).Reverse();
        return string.Join('.', names);
    }

    // Whether a folder of the path (not its file name) is Steps.
    private static bool IsBelowStepsFolder(string file)
    {
        var parts = file.Replace('\\', '/').Split('/');
        return parts.Take(parts.Length - 1).Contains(StepsFolder, StringComparer.Ordinal);
    }

    private static int Line(SyntaxNode node)
    {
        return node.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
    }

    // A file of bin/ or obj/ below the folder (the generated sources of a build).
    private static bool IsBuildOutput(string relative)
    {
        var first = relative.Split('/')[0];
        return first is "bin" or "obj";
    }
}
