namespace _42.Testing.UI.Automation.Reporting.Repository;

// The case files of a suite as one folder has them (RepositoryCases.Load): every *.md below it but README.md, read by
// RepositoryCaseParser, in the order of their paths. Find resolves an id of a link: the case of that id, else the case
// that has it as an alias (links: { testiny: 491 } for [TestCase(491)]); ids and aliases are compared without regard
// to case, and the first file wins when several have one (the check of the case files reports that).
public sealed class RepositoryCaseCatalog
{
    public RepositoryCaseCatalog(string root, bool exists, IReadOnlyList<RepositoryCaseFile> files)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(files);

        Root = root;
        Exists = exists;
        Files = files;
        Cases = [.. files.Select(file => file.Case).OfType<RepositoryCase>()];
        Problems = [.. files.SelectMany(file => file.Problems)];
    }

    // The full path of the cases folder.
    public string Root { get; }

    // Whether the folder exists; without it there are no files.
    public bool Exists { get; }

    public IReadOnlyList<RepositoryCaseFile> Files { get; }

    // The cases whose front matter has a usable id and title.
    public IReadOnlyList<RepositoryCase> Cases { get; }

    // The problems of every file, in the order of the files.
    public IReadOnlyList<RepositoryCaseProblem> Problems { get; }

    public static RepositoryCaseCatalog Empty(string root)
    {
        return new RepositoryCaseCatalog(root, exists: false, []);
    }

    // The case of the id, else the case with the alias; null for neither.
    public RepositoryCase? Find(string id)
    {
        ArgumentNullException.ThrowIfNull(id);

        var trimmed = id.Trim();
        if (trimmed.Length == 0)
        {
            return null;
        }

        return FindById(trimmed) ?? Cases.FirstOrDefault(testCase => testCase.HasAlias(trimmed));
    }

    // The case of the id itself, without its aliases.
    public RepositoryCase? FindById(string id)
    {
        ArgumentNullException.ThrowIfNull(id);

        var trimmed = id.Trim();
        return Cases.FirstOrDefault(testCase => string.Equals(testCase.Id, trimmed, StringComparison.OrdinalIgnoreCase));
    }

    // The file named after the id (<id>.md) whose front matter is not usable; null when there is none.
    public RepositoryCaseFile? FindBroken(string id)
    {
        ArgumentNullException.ThrowIfNull(id);

        var trimmed = id.Trim();
        return Files.FirstOrDefault(file => file.Case is null && string.Equals(RepositoryCases.IdOfFile(file.Path), trimmed, StringComparison.OrdinalIgnoreCase));
    }
}
