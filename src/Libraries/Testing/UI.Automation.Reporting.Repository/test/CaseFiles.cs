using System.IO.Abstractions.TestingHelpers;

namespace _42.Testing.UI.Automation.Reporting.Repository.UnitTests;

// Case files for the tests: the example of the spec (Test Management Providers, 5.1) and small ones made to order, and a
// cases folder in a MockFileSystem.
internal static class CaseFiles
{
    public const string ExamplePath = "Schemas/SchemaRestoreTests/SCH-TYP-06.md";

    public const string Example = """
        ---
        id: SCH-TYP-06
        title: "`schema type restore --version` stores an earlier version; configurations that break it need `-f`"
        priority: Medium
        test: SchemaRestoreTests.Schema_Restore(type)
        links:
          testiny: 491
        role: Owner
        modes: [P]
        covers: [restore, arg0, --version, -f, --force]
        ---

        ## Preconditions

        - A type schema of `unt` that requires `req` (v1), then one that does not (v2), then a `unt` configuration without `req`.

        ## Steps

        1. Run `schema type restore unt --version 1`.
           Expected: refused with exit 2 and the non-complying key; no new version.
        2. Run it again with `-f`.
           Expected: version 3 is stored, with a warning.
        """;

    public static readonly string BaseDirectory = MockUnixSupport.Path(@"C:\suite\bin");

    public static readonly string Root = MockUnixSupport.Path(@"C:\suite\bin\cases");

    // A well-formed case file of one step per action; links: the YAML of the links mapping, e.g. "{ testiny: 491 }".
    public static string Case(string id, string test, string? links = null, params string[] actions)
    {
        var steps = (actions.Length == 0 ? ["Run it."] : actions).Select((action, index) => $"{index + 1}. {action}\n   Expected: it works.");
        return $"---\nid: {id}\ntitle: The case {id}\ntest: {test}\n{(links is null ? string.Empty : $"links: {links}\n")}---\n\n## Steps\n\n{string.Join('\n', steps)}\n";
    }

    // A MockFileSystem with the files below Root, by their paths below it.
    public static MockFileSystem Folder(params (string Path, string Text)[] files)
    {
        var fileSystem = new MockFileSystem();
        fileSystem.Directory.CreateDirectory(Root);
        foreach (var (path, text) in files)
        {
            fileSystem.AddFile(fileSystem.Path.Combine([Root, .. path.Split('/')]), new MockFileData(text));
        }

        return fileSystem;
    }
}
