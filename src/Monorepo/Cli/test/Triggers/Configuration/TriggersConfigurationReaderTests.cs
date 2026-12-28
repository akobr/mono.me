using _42.Monorepo.Cli.Triggers;
using _42.Monorepo.Cli.Triggers.Configuration;
using Shouldly;
using Xunit;

namespace _42.Monorepo.Cli.UnitTests.Triggers.Configuration;

public class TriggersConfigurationReaderTests
{
    [Fact]
    public void Read_WithoutTriggers_HasTheDefaults()
    {
        var configuration = TriggersConfigurationReader.Read("{}");

        configuration.Shared.Select(pattern => pattern.Text).ShouldBe(["global.json", "nuget.config", "mrepo.json"]);
        configuration.Inherited.Select(pattern => pattern.Text).ShouldBe(
        [
            ".editorconfig",
            ".globalconfig",
            "Directory.Build.props",
            "Directory.Build.targets",
            "Directory.Packages.props",
            "stylecop.json",
            "version.json",
        ]);
        configuration.Ignored.ShouldBeEmpty();
        configuration.Events.ShouldBeEmpty();
    }

    [Fact]
    public void Read_KnowsEveryProperty()
    {
        var configuration = TriggersConfigurationReader.Read(
            """
            {
              // Comments are allowed, as in the rest of mrepo.json.
              "repo": { "scripts": { "lint": "npm run lint" } },
              "triggers": {
                "shared": [],
                "inherited": ["Directory.*.props"],
                "ignore": ["**/*.md"],
                "events": {
                  "deploy": {
                    "stage": 3,
                    "on": [
                      { "pullRequest": { "source": ["feat/**"], "target": ["main"], "commitTypes": ["feat", ":bug:"] } },
                      { "push": { "branches": ["main", "release/*"] } },
                      { "push": {} }
                    ]
                  }
                }
              },
              "types": { "web": { "scripts": { "deploy": "x" }, "events": { "deploy": {} } } },
              "items": [
                {
                  "path": "./src\\Area/",
                  "type": "web",
                  "dependencies": ["src/Other"],
                  "scripts": { "publish": "y" },
                  "events": {
                    "deploy": {
                      "script": "publish",
                      "on": [{ "push": {} }],
                      "environment": "prod.42.Area",
                      "secrets": ["AZURE_TOKEN"],
                      "runner": "windows-latest",
                      "requires": ["dotnet", "node"]
                    }
                  }
                },
                { "path": "src/Off", "events": { "deploy": false } },
              ]
            }
            """);

        configuration.Shared.ShouldBeEmpty();
        configuration.Inherited.Single().Text.ShouldBe("Directory.*.props");
        configuration.RepositoryScripts.Keys.ShouldBe(["lint"]);

        var definition = configuration.Events["deploy"];
        definition.Stage.ShouldBe(3);
        definition.Conditions.Select(condition => condition.Kind).ShouldBe([TriggerKind.PullRequest, TriggerKind.Push, TriggerKind.Push]);
        definition.Conditions[0].CommitTypes.ShouldBe(["feat", ":bug:"]);
        definition.Conditions[2].Branches.ShouldBeNull();

        var item = configuration.Items["src/Area"];
        item.Dependencies.ShouldBe(["src/Other"]);

        var declaration = item.Events["deploy"];
        declaration.Script.ShouldBe("publish");
        declaration.Conditions.ShouldNotBeNull().Count.ShouldBe(1);
        declaration.Environment.ShouldBe("prod.42.Area");
        declaration.Secrets.ShouldBe(["AZURE_TOKEN"]);
        declaration.Runner.ShouldBe("windows-latest");
        declaration.Requires.ShouldBe(["dotnet", "node"]);

        configuration.Items["src/Off"].Events["deploy"].IsOff.ShouldBeTrue();

        var typeDeclaration = configuration.Types["web"].Events["deploy"];
        typeDeclaration.Script.ShouldBe("deploy");
        typeDeclaration.Conditions.ShouldBeNull();
        typeDeclaration.Runner.ShouldBe("ubuntu-latest");
        typeDeclaration.Requires.ShouldBe(["dotnet"]);
    }

    [Theory]
    [InlineData("""{ "triggers": { "event": {} } }""", "triggers.event: is unknown")]
    [InlineData("""{ "triggers": { "ignore": "**/*.md" } }""", "triggers.ignore: expected a list of texts, found '**/*.md'")]
    [InlineData("""{ "triggers": { "ignore": ["*.{a,b}"] } }""", "triggers.ignore: '*.{a,b}' is not supported")]
    [InlineData("""{ "triggers": { "inherited": ["src/version.json"] } }""", "triggers.inherited: 'src/version.json' has to be the name of a file")]
    [InlineData("""{ "triggers": { "events": { "Verify": { "stage": 1, "on": [{ "push": {} }] } } } }""", "triggers.events.Verify: the name of an event")]
    [InlineData("""{ "triggers": { "events": { "a": { "on": [{ "push": {} }] } } } }""", "triggers.events.a.stage: is missing")]
    [InlineData("""{ "triggers": { "events": { "a": { "stage": 4, "on": [{ "push": {} }] } } } }""", "triggers.events.a.stage: expected a number from 1 to 3, found 4")]
    [InlineData("""{ "triggers": { "events": { "a": { "stage": 1 } } } }""", "triggers.events.a.on: is missing")]
    [InlineData("""{ "triggers": { "events": { "a": { "stage": 1, "on": [] } } } }""", "triggers.events.a.on: expected a list of at least one trigger")]
    [InlineData("""{ "triggers": { "events": { "a": { "stage": 1, "on": [{}] } } } }""", "triggers.events.a.on[0]: expected exactly one of pullRequest and push")]
    [InlineData("""{ "triggers": { "events": { "a": { "stage": 1, "on": [{ "push": {}, "pullRequest": {} }] } } } }""", "triggers.events.a.on[0]: expected exactly one of pullRequest and push")]
    [InlineData("""{ "triggers": { "events": { "a": { "stage": 1, "on": [{ "push": { "target": ["main"] } }] } } } }""", "triggers.events.a.on[0].push.target: is unknown; known are branches, commitTypes")]
    [InlineData("""{ "triggers": { "events": { "a": { "stage": 1, "on": [{ "push": { "branches": [] } }] } } } }""", "triggers.events.a.on[0].push.branches: an empty list allows nothing")]
    [InlineData("""{ "triggers": { "events": { "a": { "stage": 1, "on": [{ "push": { "commitTypes": [] } }] } } } }""", "triggers.events.a.on[0].push.commitTypes: an empty list allows nothing")]
    [InlineData("""{ "items": [{ "path": "src/A", "events": { "b": {} } }] }""", "items['src/A'].events.b: there is no event 'b'")]
    [InlineData("""{ "items": [{ "events": {} }] }""", "items[0].path: is missing")]
    [InlineData("""{ "items": [{ "scripts": { "test": "a" } }] }""", "items[0].path: is missing")]
    [InlineData("""{ "items": [{ "path": "src/A" }, { "type": "t" }] }""", "items[1].path: is missing")]
    [InlineData("""{ "items": [{ "path": "src/A" }, { "path": "src/A/" }] }""", "items['src/A']: is defined twice")]
    [InlineData("""{ "types": { "t": { "events": { "b": false } } } }""", "types.t.events.b: expected an object, found false")]
    [InlineData("""{ "items": [{ "path": "src/A", "dependencies": "src/B" }] }""", "items['src/A'].dependencies: expected a list of texts")]
    [InlineData("""{ "triggers": { "ignore": ["docs/**", " *.md"] } }""", "triggers.ignore[1]: ' *.md' has white space at its start or end")]
    [InlineData("""{ "triggers": { "events": { "a": { "stage": 1, "on": [{ "push": { "commitTypes": ["feat "] } }] } } } }""", "triggers.events.a.on[0].push.commitTypes[0]: 'feat ' has white space at its start or end")]
    [InlineData("""{ "triggers": { "events": { "a": { "stage": 1, "on": [{ "push": { "commitTypes": ["feat fix"] } }] } } } }""", "triggers.events.a.on[0].push.commitTypes: 'feat fix' is no type of a commit")]
    [InlineData("""{ "triggers": { "events": { "a": { "stage": 1, "on": [{ "push": { "commitTypes": ["feat,fix"] } }] } } } }""", "triggers.events.a.on[0].push.commitTypes: 'feat,fix' is no type of a commit")]
    [InlineData("""{ "repo": { "shell": false } }""", "repo.shell: expected a text, found false")]
    [InlineData("""{ "items": [{ "path": "src/A", "type": 5 }] }""", "items['src/A'].type: expected a text, found 5")]
    [InlineData("""{ "items": [{ "path": "src/A", "type": ["web"] }] }""", "items['src/A'].type: expected a text, found an array")]
    [InlineData("""{ "items": [{ "path": "src/A", "scripts": { "test": ["a", "b"] } }] }""", "items['src/A'].scripts.test: expected a text, found an array")]
    [InlineData("""{ "types": { "t": { "scripts": { "test": false } } } }""", "types.t.scripts.test: expected a text, found false")]
    [InlineData("""{ "repo": { "scripts": "x" } }""", "repo.scripts: expected an object, found 'x'")]
    [InlineData("""{ "types": { "t": {}, "t": {} } }""", "types.t: is defined twice")]
    [InlineData("""{ "types": { "t": {}, "T": {} } }""", "types.T: is defined twice")]
    [InlineData("""{ "types": { "t": { "events": {}, "events": {} } } }""", "types.t.events: is defined twice")]
    [InlineData("""{ "types": {}, "types": {} }""", "types: is defined twice")]
    [InlineData("""{ "triggers": {}, "Triggers": {} }""", "Triggers: is defined twice")]
    [InlineData("""{ "items": [{ "path": "src/A", "events": {}, "scripts": {}, "events": {} }] }""", "items['src/A'].events: is defined twice")]
    [InlineData("""{ "repo": { "scripts": { "test": "a", "test": "b" } } }""", "repo.scripts.test: is defined twice")]
    [InlineData("""{ "items": [{ "path": "src/A", "scripts": { "test": "a", "Test": "b" } }] }""", "items['src/A'].scripts.Test: is defined twice")]
    [InlineData("""{ "types": { "t": { "scripts": { "test": "a", "Test": "b" } } } }""", "types.t.scripts.Test: is defined twice")]
    [InlineData("""{ "items": {} }""", "items: expected an array, found an object")]
    [InlineData("""{ "types": [] }""", "types: expected an object, found an array")]
    public void Read_NamesThePlaceOfAMistake(string json, string expected)
    {
        var exception = Should.Throw<TriggerException>(() => TriggersConfigurationReader.Read(json));

        exception.Messages.ShouldContain(message => message.StartsWith($"mrepo.json: {expected}", StringComparison.Ordinal), exception.Message);
    }

    [Theory]
    [InlineData("""{ "secrets": ["TOKEN"] }""", "secrets: needs an environment")]
    [InlineData("""{ "environment": "e", "secrets": ["MREPO_EVENT"] }""", "secrets: 'MREPO_EVENT' is no name of a secret")]
    [InlineData("""{ "environment": "e", "secrets": ["A B"] }""", "secrets: 'A B' is no name of a secret")]
    [InlineData("""{ "script": "build:app" }""", "script: the name 'build:app' cannot have a ':'")]
    [InlineData("""{ "environment": "" }""", "environment: expected a text")]
    [InlineData("""{ "runner": "${{ x }}" }""", "runner: '${{ x }}' is no label of a runner")]
    [InlineData("""{ "requires": ["python"] }""", "requires: 'python' is unknown")]
    [InlineData("""{ "scripts": "x" }""", "scripts: is unknown")]
    [InlineData("""{ "script": "a", "Script": "b" }""", "Script: is defined twice")]
    [InlineData("true", " expected an object or false, found true")]
    public void Read_ChecksADeclaration(string declaration, string expected)
    {
        var json = $$"""
            {
              "triggers": { "events": { "a": { "stage": 1, "on": [{ "push": {} }] } } },
              "items": [{ "path": "src/A", "events": { "a": {{declaration}} } }]
            }
            """;

        var separator = expected.StartsWith(' ') ? ":" : ".";
        var exception = Should.Throw<TriggerException>(() => TriggersConfigurationReader.Read(json));

        exception.Messages.Single().ShouldStartWith($"mrepo.json: items['src/A'].events.a{separator}{expected}");
    }

    [Fact]
    public void Read_ReportsAllMistakesAtOnce()
    {
        var exception = Should.Throw<TriggerException>(() => TriggersConfigurationReader.Read(
            """{ "triggers": { "shard": [], "events": { "a": { "stage": 0, "on": [{ "push": {} }] } } } }"""));

        exception.Messages.Count.ShouldBe(2);
    }

    [Theory]
    [InlineData("{")]
    [InlineData("[]")]
    [InlineData("")]
    public void Read_RefusesWhatIsNoObject(string json)
    {
        Should.Throw<TriggerException>(() => TriggersConfigurationReader.Read(json));
    }

    [Theory]
    [InlineData("""{ "items": null, "types": null, "repo": 1, "release": null }""")]
    [InlineData("""{ "items": [1, null, { "name": "no path" }], "types": { "t": {} } }""")]
    [InlineData("""{ "items": [{ "path": "src/A", "type": null }], "repo": { "shell": null, "scripts": null }, "custom": { "a": 1 } }""")]
    public void Read_ToleratesTheRestOfTheFile(string json)
    {
        TriggersConfigurationReader.Read(json).Events.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("""{ "release": { "branches": ["main"], "branches": ["release"] } }""", "cannot be loaded: A duplicate key 'release:branches:0' was found.")]
    [InlineData("""{ "custom": { "a": 1, "A": 2 } }""", "cannot be loaded: A duplicate key 'custom:A' was found.")]
    [InlineData("""{ "custom": { "a": "\ud800" } }""", "is no valid JSON: ")]
    [InlineData("""{ "items": [{ "path": "\ud800" }] }""", "is no valid JSON: ")]
    public void Read_RefusesWhatTheToolCannotLoad(string json, string expected)
    {
        var exception = Should.Throw<TriggerException>(() => TriggersConfigurationReader.Read(json));

        exception.Messages.Single().ShouldStartWith($"mrepo.json {expected}");
    }
}
