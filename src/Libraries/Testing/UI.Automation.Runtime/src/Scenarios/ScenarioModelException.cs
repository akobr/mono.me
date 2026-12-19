namespace _42.Testing.UI.Automation.Runtime.Scenarios;

// The JSON models of a test class are wrong. Problems holds one line per problem, each naming the file, the method, the
// variant (its index, and its $name when it has one) and what is wrong, e.g.
// "SchemaRestoreTests.json: Schema_Restore[2]: $name is missing."; the message is the one problem, or all of them.
public sealed class ScenarioModelException : Exception
{
    public ScenarioModelException(IReadOnlyList<string> problems, Exception? innerException = null)
        : base(Format(problems), innerException)
    {
        Problems = [.. problems];
    }

    public IReadOnlyList<string> Problems { get; }

    private static string Format(IReadOnlyList<string> problems)
    {
        ArgumentNullException.ThrowIfNull(problems);
        if (problems.Count == 0)
        {
            throw new ArgumentException("A scenario model exception needs a problem.", nameof(problems));
        }

        return problems.Count == 1
            ? problems[0]
            : $"{problems.Count} problems in the JSON models:{Environment.NewLine}{string.Join(Environment.NewLine, problems.Select(problem => "- " + problem))}";
    }
}
