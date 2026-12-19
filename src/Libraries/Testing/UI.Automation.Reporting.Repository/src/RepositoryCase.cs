namespace _42.Testing.UI.Automation.Reporting.Repository;

// One case of repository mode, as its markdown file has it: the keys the provider reads from the front matter (id,
// title, priority, test and the aliases of links), the text of ## Preconditions (null without one) and the steps of
// ## Steps (empty when the body has a problem). Every other key of the front matter is the suite's own, e.g. the CLI
// suite's role, modes and covers: Properties holds them by name, a scalar as a string (null for ~, null or nothing), a
// sequence as an IReadOnlyList<object?> and a mapping as an IReadOnlyDictionary<string, object?>. Path is the file's
// path below the cases folder, '/'-separated, e.g. Schemas/SchemaRestoreTests/SCH-TYP-06.md.
public sealed record RepositoryCase(
    string Id,
    string Title,
    string? Priority,
    string? Test,
    IReadOnlyList<RepositoryCaseAlias> Aliases,
    string? Preconditions,
    IReadOnlyList<TestCaseStep> Steps,
    IReadOnlyDictionary<string, object?> Properties,
    string Path)
{
    // The folder of the file below the cases folder, '/'-separated, e.g. Schemas/SchemaRestoreTests; empty for a file at
    // the top.
    public string Folder => Path.LastIndexOf('/') is var index and >= 0 ? Path[..index] : string.Empty;

    // The file's name without .md, which is the case's id in a well-formed folder.
    public string FileId => RepositoryCases.IdOfFile(Path);

    // A scalar key of the suite, e.g. role; null when the key is missing, null or not a scalar.
    public string? Text(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return Properties.TryGetValue(key, out var value) ? value as string : null;
    }

    // A key of the suite as a list of scalars, e.g. modes: [P]; a scalar is a list of one, and a missing or null key
    // an empty list. Items that are not scalars are left out.
    public IReadOnlyList<string> List(string key)
    {
        ArgumentNullException.ThrowIfNull(key);

        return Properties.TryGetValue(key, out var value)
            ? value switch
            {
                string text => [text],
                IReadOnlyList<object?> items => [.. items.OfType<string>()],
                _ => [],
            }
            : [];
    }

    // Whether the id is the case's id or one of its aliases (of any system), without regard to case.
    public bool IsNamedBy(string id)
    {
        ArgumentNullException.ThrowIfNull(id);

        var trimmed = id.Trim();
        return string.Equals(Id, trimmed, StringComparison.OrdinalIgnoreCase) || HasAlias(trimmed);
    }

    // Whether the id is one of the case's aliases, of any system, without regard to case.
    public bool HasAlias(string id)
    {
        ArgumentNullException.ThrowIfNull(id);

        var trimmed = id.Trim();
        return Aliases.Any(alias => string.Equals(alias.Id, trimmed, StringComparison.OrdinalIgnoreCase));
    }
}
