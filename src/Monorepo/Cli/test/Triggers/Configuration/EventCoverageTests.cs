using _42.Monorepo.Cli.Triggers.Configuration;
using _42.Monorepo.Cli.Triggers.Snapshots;
using _42.Monorepo.Cli.UnitTests.Triggers.Testing;
using Shouldly;
using Xunit;

namespace _42.Monorepo.Cli.UnitTests.Triggers.Configuration;

public class EventCoverageTests
{
    private const string EVENTS = """ "triggers": { "events": { "verify": { "stage": 1, "on": [{ "push": {} }] } } } """;

    private static readonly string[] Files =
    [
        "src/Platform/Api/Api.csproj",
        "src/Platform/ui.admin/src/package.json",
        "src/Libraries/CLI/Toolkit/Toolkit.csproj",
        "src/Libraries/Async/Async.csproj",
    ];

    [Fact]
    public void ADeclarationCoversEverythingBelowUpToTheNextOne()
    {
        // The example of the design: one job for the platform, and another one with Node for its UI.
        var coverage = Create(
            """
            "items": [
              { "path": "src/Platform", "events": { "verify": {} } },
              { "path": "src/Platform/ui.admin", "events": { "verify": { "requires": ["node"] } } }
            ]
            """);

        Describe(coverage).ShouldBe(
        [
            "src/Platform: src/Platform, src/Platform/Api",
            "src/Platform/ui.admin: src/Platform/ui.admin",
        ]);
    }

    [Fact]
    public void ADeclarationOnTheTypeOfAWorksteadCoversItsProjects()
    {
        var coverage = Create(""" "types": { "dotnet-workstead": { "events": { "verify": {} } } } """);

        Describe(coverage).ShouldBe(["src/Libraries/CLI: src/Libraries/CLI, src/Libraries/CLI/Toolkit"]);
    }

    [Fact]
    public void AnItemReplacesTheTypesBelowIt()
    {
        var coverage = Create(
            """
            "types": { "dotnet-project": { "events": { "verify": {} } } },
            "items": [{ "path": "src/Platform", "events": { "verify": {} } }]
            """);

        Describe(coverage).ShouldBe(
        [
            "src/Libraries/Async: src/Libraries/Async",
            "src/Libraries/CLI/Toolkit: src/Libraries/CLI/Toolkit",
            "src/Platform: src/Platform, src/Platform/Api, src/Platform/ui.admin",
        ]);
    }

    [Fact]
    public void FalseTurnsOffOnlyTheEventOfTheType()
    {
        var coverage = Create(
            """
            "types": { "dotnet-project": { "events": { "verify": {} } } },
            "items": [
              { "path": "src/Platform/Api", "events": { "verify": false } },
              { "path": "src/Libraries", "events": { "verify": {} } },
              { "path": "src/Libraries/Async", "events": { "verify": false } }
            ]
            """);

        Describe(coverage).ShouldBe(
        [
            "src/Libraries: src/Libraries, src/Libraries/Async, src/Libraries/CLI, src/Libraries/CLI/Toolkit",
            "src/Platform/ui.admin: src/Platform/ui.admin",
        ]);
    }

    [Fact]
    public void Find_KnowsWhoIsResponsible()
    {
        var coverage = Create(""" "items": [{ "path": "src/Platform", "events": { "verify": {} } }] """);

        coverage.Find("src/Platform/Api").ShouldNotBeNull().Item.Path.ShouldBe("src/Platform");
        coverage.Find("src/Libraries").ShouldBeNull();
        coverage.Find(".").ShouldBeNull();
    }

    private static IEnumerable<string> Describe(EventCoverage coverage)
    {
        return coverage.Declarations.Select(declared => $"{declared.Item.Path}: {string.Join(", ", declared.CoveredItems)}");
    }

    private static EventCoverage Create(string members)
    {
        var configuration = TriggersConfigurationReader.Read($"{{ {EVENTS}, {members} }}");
        return EventCoverage.Create("verify", configuration, RepositoryItems.Create(new MemorySnapshot(Files), configuration));
    }
}
