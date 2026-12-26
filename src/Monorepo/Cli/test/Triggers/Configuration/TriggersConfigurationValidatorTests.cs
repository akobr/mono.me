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
    [InlineData(""" "items": [{ "path": "src/Gone" }] """)]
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
    public void Validate_FindsWhatWouldNeverRun(string members, string expected)
    {
        Validate(members).ShouldBe([expected]);
    }

    [Fact]
    public void GetNotes_NamesATypeInOtherCase()
    {
        var configuration = TriggersConfigurationReader.Read("""{ "types": { "web": {} }, "items": [{ "path": "src/A", "type": "Web" }, { "path": "src/B", "type": "new" }] }""");

        TriggersConfigurationValidator.GetNotes(configuration).Single().ShouldContain("items['src/A'].type");
    }

    private static IReadOnlyList<string> Validate(string members)
    {
        var configuration = TriggersConfigurationReader.Read($"{{ {EVENTS}, {members} }}");
        var snapshot = new MemorySnapshot("src/A/App/App.csproj", "src/A/B/B.csproj", "src/A/C/C.csproj", "src/A/D/D.csproj", ".mrepo/scripts/from-file.ps1");
        var items = RepositoryItems.Create(snapshot, configuration);
        var coverages = new Dictionary<string, EventCoverage> { ["verify"] = EventCoverage.Create("verify", configuration, items) };
        return TriggersConfigurationValidator.Validate(configuration, snapshot, items, coverages);
    }
}
