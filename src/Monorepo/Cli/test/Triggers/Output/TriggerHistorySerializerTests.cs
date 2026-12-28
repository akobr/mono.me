using System.Text.Json;
using _42.Monorepo.Cli.Triggers;
using _42.Monorepo.Cli.Triggers.History;
using _42.Monorepo.Cli.Triggers.Output;
using _42.Monorepo.Cli.UnitTests.Triggers.Testing;
using Shouldly;
using Xunit;

namespace _42.Monorepo.Cli.UnitTests.Triggers.Output;

public sealed class TriggerHistorySerializerTests : IDisposable
{
    private readonly HistorySandbox _shop = new();

    public void Dispose()
    {
        _shop.Dispose();
    }

    [Fact]
    public void TheWholeFile()
    {
        var first = _shop.CommitShop();
        var last = _shop.Change("fix(core)!: round <b> & \"ž\"", "src/Shop/Core/a.cs");

        var history = _shop.Replay(new HistoryRequest
        {
            Range = $"{first.Sha}..main",
            Filter = new HistoryFilter { Item = "src/Shop", Event = "verify" },
        });

        // The plan is the one of 'trigger plan', which has its own tests.
        var plan = TriggerPlanSerializer.Serialize(history.Steps.Single().Plan!).ReplaceLineEndings("\n      ");

        TriggerHistorySerializer.Serialize(history, "1.2.3").ShouldBe(
            $$"""
            {
              "schema": 1,
              "tool": "1.2.3",
              "notice": "This is what should have started, not what really ran.",
              "context": {
                "kind": "push",
                "branch": "main",
                "local": false
              },
              "asOne": false,
              "range": {
                "from": "{{first.Sha}}",
                "to": "{{last.Sha}}"
              },
              "filter": {
                "item": "src/Shop",
                "event": "verify"
              },
              "notes": [],
              "replayed": 1,
              "unplanned": 0,
              "steps": [
                {
                  "base": "{{first.Sha}}",
                  "head": "{{last.Sha}}",
                  "commits": [
                    {
                      "id": "{{last.Sha}}",
                      "subject": "fix(core)!: round <b> & \"ž\"",
                      "author": "Test",
                      "written": "2026-01-01T12:02:00+00:00",
                      "committed": "2026-01-01T12:02:00+00:00",
                      "type": "fix"
                    }
                  ],
                  "changedFiles": [
                    "src/Shop/Core/a.cs"
                  ],
                  "notes": [],
                  "plan": {{plan}},
                  "errors": []
                }
              ]
            }
            """.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void WhatIsNotThereIsMissing()
    {
        _shop.Git.Commit("no type", ("mrepo.json", "{"));

        var root = JsonDocument.Parse(TriggerHistorySerializer.Serialize(_shop.Replay(), "1")).RootElement;
        var step = root.GetProperty("steps").EnumerateArray().Single();

        root.GetProperty("range").TryGetProperty("from", out _).ShouldBeFalse();
        root.GetProperty("filter").EnumerateObject().ShouldBeEmpty();
        root.GetProperty("unplanned").GetInt32().ShouldBe(1);
        step.TryGetProperty("base", out _).ShouldBeFalse();
        step.TryGetProperty("plan", out _).ShouldBeFalse();
        step.GetProperty("commits")[0].TryGetProperty("type", out _).ShouldBeFalse();
        step.GetProperty("changedFiles").GetArrayLength().ShouldBe(1);
        step.GetProperty("errors").GetArrayLength().ShouldBe(1);
    }

    [Fact]
    public void APullRequestHasItsBranches()
    {
        _shop.CommitShop();
        var history = _shop.Replay(new HistoryRequest { Kind = TriggerKind.PullRequest, Source = "feat/a", AsOne = true });

        var root = JsonDocument.Parse(TriggerHistorySerializer.Serialize(history, "1")).RootElement;

        root.GetProperty("context").GetRawText().ReplaceLineEndings(string.Empty).Replace(" ", string.Empty)
            .ShouldBe("""{"kind":"pullRequest","source":"feat/a","target":"main","local":false}""");
        root.GetProperty("asOne").GetBoolean().ShouldBeTrue();
    }

    [Fact]
    public void TheSameCommitsGiveTheSameFile()
    {
        _shop.CommitShop();
        _shop.Change("fix: 1", "src/Shop/Core/a.cs");

        var text = TriggerHistorySerializer.Serialize(_shop.Replay(), "1");

        TriggerHistorySerializer.Serialize(_shop.Replay(), "1").ShouldBe(text);
        text.ShouldNotContain('\r');
        text.ShouldNotContain(Path.GetFileName(Path.GetDirectoryName(_shop.Git.Path)!));
    }
}
