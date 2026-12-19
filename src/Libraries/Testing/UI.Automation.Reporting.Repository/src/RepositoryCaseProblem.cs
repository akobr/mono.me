namespace _42.Testing.UI.Automation.Reporting.Repository;

// What is wrong with a case file: the file (its path below the cases folder), the line (1-based; null for the whole
// file) and why, e.g. "Schemas/SchemaRestoreTests/SCH-TYP-06.md, line 14: step 3 follows step 1, ...".
public sealed record RepositoryCaseProblem(string Path, int? Line, string Message)
{
    public override string ToString()
    {
        return Line is { } line ? $"{Path}, line {line}: {Message}" : $"{Path}: {Message}";
    }
}
