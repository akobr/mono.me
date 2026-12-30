using System.Text;
using LibGit2Sharp;
using GitCommands = LibGit2Sharp.Commands;

namespace _42.Monorepo.Cli.UnitTests.Testing;

/// <summary>
/// A real mono-repository in a temporary folder: the workstead 'Shop' with the project 'Api'.
/// </summary>
internal sealed class GitSandbox : IDisposable
{
    private const string MREPO_JSON = """
        {
          "repo": { "name": "demo", "features": [ "git-version" ] },
          "release": {
            "branches": [ "^refs/heads/main$" ],
            "changes": { "minor": [ "feat" ], "patch": [ "fix" ], "harmless": [ "docs" ] }
          }
        }
        """;

    private readonly string _root;
    private int _commitCount;

    /// <param name="version">The version in the version.json of the root, or null for a repository without the file.</param>
    public GitSandbox(string? version)
    {
        _root = Directory.CreateTempSubdirectory("mrepo-tests-").FullName;
        Path = System.IO.Path.Combine(_root, "demo");
        LibGit2Sharp.Repository.Init(Path);
        Repository = new Repository(Path);

        // Independent of 'init.defaultBranch', 'core.autocrlf' and the user of the machine.
        Repository.Refs.UpdateTarget("HEAD", "refs/heads/main");
        Repository.Config.Set("core.autocrlf", false);
        Repository.Config.Set("user.name", "Test");
        Repository.Config.Set("user.email", "test@example.com");

        Write("mrepo.json", MREPO_JSON);
        Write("src/Shop/Api/src/Api.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />");

        if (version is not null)
        {
            Write("version.json", $$"""{ "version": "{{version}}" }""");
        }

        Commit("feat: add the shop");
    }

    public string Path { get; }

    public Repository Repository { get; }

    public void Write(string path, string text)
    {
        var fullPath = System.IO.Path.Combine(Path, path);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(fullPath)!);
        File.WriteAllText(fullPath, text);
    }

    public string Read(string path) => File.ReadAllText(System.IO.Path.Combine(Path, path));

    public bool Exists(string path) => File.Exists(System.IO.Path.Combine(Path, path));

    /// <summary>
    /// Commits a change of the workstead.
    /// </summary>
    /// <param name="message">The message of the commit.</param>
    /// <param name="date">The date of the commit, by default a minute after the previous one.</param>
    public void Commit(string message, DateTimeOffset? date = null)
    {
        _commitCount++;
        Write($"src/Shop/change-{_commitCount}.txt", message);
        GitCommands.Stage(Repository, "*");
        var signature = new Signature("Test", "test@example.com", date ?? new DateTimeOffset(2026, 1, 1, 12, _commitCount, 0, TimeSpan.Zero));
        Repository.Commit(message, signature, signature);
    }

    /// <summary>
    /// Commits a file of the workstead many times, each time with the other one of two texts. Git gets only one new object
    /// for each commit, so this is much faster than one commit after another.
    /// </summary>
    public void CommitMany(string message, int count)
    {
        var commit = Repository.Head.Tip;
        var (first, second) = (CreateTree(commit, "first"), CreateTree(commit, "second"));

        for (var i = 1; i <= count; i++)
        {
            var signature = new Signature("Test", "test@example.com", commit.Author.When.AddSeconds(1));
            commit = Repository.ObjectDatabase.CreateCommit(
                signature, signature, message, commit.Tree.Equals(first) ? second : first, [commit], prettifyMessage: false);
        }

        Repository.Reset(ResetMode.Hard, commit);
    }

    public void Dispose()
    {
        Repository.Dispose();

        // Git writes its objects read-only, which Windows does not delete.
        foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(_root, recursive: true);
    }

    private Tree CreateTree(Commit commit, string text)
    {
        using var content = new MemoryStream(Encoding.UTF8.GetBytes(text));
        var file = Repository.ObjectDatabase.CreateBlob(content);
        return Repository.ObjectDatabase.CreateTree(
            TreeDefinition.From(commit).Add("src/Shop/many.txt", file, Mode.NonExecutableFile));
    }
}
