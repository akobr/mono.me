using _42.Monorepo.Cli.Triggers.Configuration;
using _42.Monorepo.Cli.Triggers.Snapshots;
using _42.Monorepo.Cli.UnitTests.Triggers.Testing;
using Shouldly;
using Xunit;

namespace _42.Monorepo.Cli.UnitTests.Triggers.Configuration;

public class TriggersConfigurationValidatorTests
{
    private const string EVENTS = """ "triggers": { "events": { "verify": { "stage": 1, "on": [{ "push": {} }] } } } """;

    [Theory]
    [InlineData(""" "repo": { "scripts": { "verify": "x" } }, "items": [{ "path": "src/A/App", "events": { "verify": {} } }] """)]
    [InlineData(""" "items": [{ "path": "src/A", "scripts": { "test": "x" } }, { "path": "src/A/App", "events": { "verify": { "script": "TEST" } } }] """)]
    [InlineData(""" "types": { "dotnet-project": { "scripts": { "verify": "x" }, "events": { "verify": {} } } } """)]
    [InlineData(""" "items": [{ "path": "src/A/App", "events": { "verify": { "script": "from-file" } } }] """)]
    [InlineData(""" "repo": { "shell": "C:\\\\Tools\\\\PWSH.exe" }, "items": [{ "path": "src/A/App", "events": { "verify": { "script": "From-File" } } }] """)]
    [InlineData(""" "types": { "dotnet-project": { "scripts": { "verify": "x" } } }, "items": [{ "path": "src/A/App", "scripts": { "verify": "" }, "events": { "verify": {} } }] """)]
    [InlineData(""" "types": { "dotnet-project": { "scripts": { "verify": "x" } } }, "items": [{ "path": "src/A/App", "scripts": { "verify": null }, "events": { "verify": {} } }] """)]
    [InlineData(""" "items": [{ "path": "src/Gone" }] """)]
    [InlineData(""" "items": [{ "path": "external/submodule", "name": "Submodule", "scripts": { "test": "x" } }] """)]
    [InlineData(""" "types": { "dotnet-project": { "scripts": { "verify": "x" }, "events": { "verify": {} } } }, "items": [{ "path": "src/A/App", "events": { "verify": false } }] """)]
    public void Validate_AcceptsEveryPlaceOfAScript(string members)
    {
        Validate(members).ShouldBeEmpty();
    }

    [Theory]
    [InlineData(""" "items": [{ "path": "src/A/App", "events": { "verify": {} } }] """, "mrepo.json: items['src/A/App'].events.verify: there is no script 'verify' for src/A/App")]
    [InlineData(""" "types": { "dotnet-project": { "events": { "verify": {} } } } """, "mrepo.json: types.dotnet-project.events.verify: there is no script 'verify' for src/A/App, src/A/B, src/A/C and 1 more")]
    [InlineData(""" "repo": { "scripts": { "verify": "x" } }, "items": [{ "path": "src/Gone", "events": { "verify": {} } }] """, "mrepo.json: items['src/Gone']: there is no such item in the repository")]
    [InlineData(""" "items": [{ "path": "src/Gone", "dependencies": ["src/A"] }] """, "mrepo.json: items['src/Gone']: there is no such item in the repository")]
    [InlineData(""" "items": [{ "path": "src/A/App", "events": { "verify": false } }] """, "mrepo.json: items['src/A/App'].events.verify: there is nothing to turn off, the type of the item (dotnet-project) has no event 'verify'")]
    [InlineData(""" "items": [{ "path": "src/a/app" }] """, "mrepo.json: items['src/a/app']: there is no such item in the repository; did you mean 'src/A/App'?")]
    [InlineData(""" "items": [{ "path": "src/a/app", "type": "x", "events": { "verify": {} } }] """, "mrepo.json: items['src/a/app']: there is no such item in the repository; did you mean 'src/A/App'?")]
    [InlineData(""" "repo": { "shell": "bash" }, "items": [{ "path": "src/A/App", "events": { "verify": { "script": "from-file" } } }] """, "mrepo.json: items['src/A/App'].events.verify: there is no script 'from-file' for src/A/App")]
    [InlineData(""" "repo": { "scripts": { "verify": "x" } }, "items": [{ "path": "src/A", "scripts": { "verify": " " } }, { "path": "src/A/App", "events": { "verify": {} } }] """, "mrepo.json: items['src/A/App'].events.verify: there is no script 'verify' for src/A/App")]
    [InlineData(""" "repo": { "scripts": { "from-file": "" } }, "items": [{ "path": "src/A/App", "events": { "verify": { "script": "from-file" } } }] """, "mrepo.json: items['src/A/App'].events.verify: there is no script 'from-file' for src/A/App")]
    [InlineData(""" "repo": { "scripts": { "verify": "x" } }, "items": [{ "path": "src/A/App", "scripts": { "verify": null }, "events": { "verify": {} } }] """, "mrepo.json: items['src/A/App'].events.verify: there is no script 'verify' for src/A/App")]
    [InlineData(""" "items": [{ "path": "src/A/App", "events": { "verify": { "script": "folder/from-file" } } }] """, "mrepo.json: items['src/A/App'].events.verify: there is no script 'folder/from-file' for src/A/App")]
    [InlineData(""" "items": [{ "path": "src/A/App", "events": { "verify": { "script": "a-folder" } } }] """, "mrepo.json: items['src/A/App'].events.verify: there is no script 'a-folder' for src/A/App")]
    [InlineData(""" "repo": { "scripts": { "verify": "x" } }, "items": [{ "path": "external/submodule", "events": { "verify": {} } }] """, "mrepo.json: items['external/submodule']: there is no such item in the repository")]
    public void Validate_FindsWhatWouldNeverRun(string members, string expected)
    {
        Validate(members).ShouldBe([expected]);
    }

    [Fact]
    public void GetNotes_NamesEveryUnknownType()
    {
        var configuration = TriggersConfigurationReader.Read(
            """
            {
              "types": { "web": {} },
              "items": [
                { "path": "src/A", "type": "Web" },
                { "path": "src/B", "type": "new" },
                { "path": "src/C", "type": "web" },
                { "path": "src/D", "type": "dotnet-project" },
                { "path": "src/E" }
              ]
            }
            """);

        TriggersConfigurationValidator.GetNotes(configuration).ShouldBe(
        [
            "mrepo.json: items['src/A'].type: there is no type 'Web', only one in other case",
            "mrepo.json: items['src/B'].type: there is no type 'new'",
        ]);
    }

    private static IReadOnlyList<string> Validate(string members)
    {
        var configuration = TriggersConfigurationReader.Read($"{{ {EVENTS}, {members} }}");
        var snapshot = new MemorySnapshot("src/A/App/App.csproj", "src/A/B/B.csproj", "src/A/C/C.csproj", "src/A/D/D.csproj", ".mrepo/scripts/from-file.ps1", ".mrepo/scripts/folder/from-file.ps1", ".mrepo/scripts/a-folder.ps1/readme.txt", "external/submodule");
        var items = RepositoryItems.Create(snapshot, configuration);
        var coverages = new Dictionary<string, EventCoverage> { ["verify"] = EventCoverage.Create("verify", configuration, items) };
        return TriggersConfigurationValidator.Validate(configuration, snapshot, items, coverages);
    }
}
