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
}
