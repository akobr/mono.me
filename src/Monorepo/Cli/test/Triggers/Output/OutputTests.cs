using System.Text.Json;
using _42.Monorepo.Cli.Triggers;
using _42.Monorepo.Cli.Triggers.Output;
using _42.Monorepo.Cli.Triggers.Planning;
using _42.Monorepo.Cli.UnitTests.Triggers.Testing;
using Shouldly;
using Xunit;

namespace _42.Monorepo.Cli.UnitTests.Triggers.Output;

public class OutputTests
{
    [Theory]
    [InlineData("::set-env name=A::b", ": :set-env name=A::b")]
    [InlineData("  ::error::x", "  : :error::x")]
    [InlineData("a ::error::x", "a ::error::x")]
    [InlineData("a ##[error]x", "a ## [error]x")]
    [InlineData("a\r\n::error::x", "a  ::error::x")]
    [InlineData("a\u001b[31mb", "a [31mb")]
    [InlineData("a\u202eb\u2028c", "a b c")]
    [InlineData("příliš ✨", "příliš ✨")]
    public void ALineOfALogIsNoCommand(string text, string expected)
    {
        LogText.CreateLine(text).ShouldBe(expected);
    }

    [Theory]
    [InlineData("a\tb\r\nc", "a\\tb\\r\\nc")]
    [InlineData("a\u001b[31mb", "a\\u001B[31mb")]
    [InlineData("a\u202eb\u2028c\u2069", "a\\u202Eb\\u2028c\\u2069")]
    [InlineData("příliš ✨ .\\build", "příliš ✨ .\\build")]
    public void WhatNobodySeesIsShown(string text, string expected)
    {
        LogText.EscapeControls(text).ShouldBe(expected);
    }

    [Fact]
    public void AnAnnotationKeepsItsText()
    {
        LogText.CreateAnnotation("error", "100%\r\n::error::x").ShouldBe("::error::100%25%0D%0A::error::x");
    }

    [Theory]
    [InlineData("src/A/App.csproj", "src/A/App&#46;csproj")]
    [InlineData("www.example.com", "www&#46;example&#46;com")]
    [InlineData("a|b", "a&#124;b")]
    [InlineData("<img src=x>", "&#60;img src&#61;x&#62;")]
    [InlineData("[a](javascript:b)", "&#91;a&#93;(javascript&#58;b)")]
    [InlineData("`*_~#@&\\", "&#96;&#42;&#95;&#126;&#35;&#64;&#38;&#92;")]
    [InlineData("✨ ž", "&#10024; ž")]
    public void MarkdownIsText(string text, string expected)
    {
        MarkdownText.Escape(text).ShouldBe(expected);
    }

    [Fact]
    public void TheTextOfAPlanSaysWhatRunsAndWhy()
    {
        var text = string.Join('\n', TriggerPlanWriter.CreateText(CreatePlan(), withReasons: true));

        text.ShouldBe(
            """
            A pull request from 'feat/a' to 'main'
            Commits base..head: 2 commits, 2 changed files, 3 affected items.

            Stage 1
              verify src/A
                script 'verify' on ubuntu-latest
                src/A/Lib: src/A/Lib/Lib.cs changed in commit1 "feat: x" (and 1 more affected item)

            Skipped
              deploy src/A: it starts on a push

            Affected items (3)
              .
                readme.md changed in commit2 "ci: y"
              src/A/App
                src/A/App/App.csproj uses src/A/Lib; src/A/Lib/Lib.cs changed in commit1 "feat: x"
              src/A/Lib
                src/A/Lib/Lib.cs changed in commit1 "feat: x"

            Changed files (2)
              readme.md
              src/A/Lib/Lib.cs

            Problems
              The trailer 'Mrepo-Trigger: verify src/X' of commit2 "ci: y" cannot be followed: there is no item 'src/X'.
            """.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void TheMarkdownOfAPlanIsATable()
    {
        var markdown = TriggerPlanWriter.CreateMarkdown(CreatePlan());

        markdown.ShouldNotContain("\r");
        markdown.ShouldContain("### Problems\n\n- The trailer 'Mrepo-Trigger&#58; verify src/X'");
        markdown.ShouldContain("| Stage | Event | Item | Script | Environment | Why |\n| --- | --- | --- | --- | --- | --- |\n| 1 | verify | src/A | verify |  | src/A/Lib&#58; src/A/Lib/Lib&#46;cs changed");
        markdown.ShouldContain("<details><summary>Affected items (3)</summary>");
    }

    [Fact]
    public void TheMarkdownOfALargePlanSaysWhatItLeavesOut()
    {
        var plan = CreatePlan() with { ChangedFiles = Enumerable.Range(0, 60).Select(index => $"file{index}").ToList() };

        var markdown = TriggerPlanWriter.CreateMarkdown(plan);

        markdown.ShouldContain("file49 |\n\nAnd 10 more; the file of the plan has all.");
        markdown.ShouldNotContain("file50");
    }

    [Fact]
    public void ThePlanSurvivesItsFile()
    {
        var plan = CreatePlan();
        var json = TriggerPlanSerializer.Serialize(plan);
        var read = TriggerPlanSerializer.Deserialize(json);

        TriggerPlanSerializer.Serialize(read).ShouldBe(json);
        read.FindEvent("verify", "src/A").ShouldNotBeNull().Affected.ShouldBe(["src/A/App", "src/A/Lib"]);

        // The names that the action reads.
        using var document = JsonDocument.Parse(json);
        document.RootElement.GetProperty("schema").GetInt32().ShouldBe(1);
        document.RootElement.GetProperty("context").GetProperty("kind").GetString().ShouldBe("pullRequest");
        document.RootElement.GetProperty("problems").GetArrayLength().ShouldBe(1);
        var planned = document.RootElement.GetProperty("stages").GetProperty("1")[0];
        planned.EnumerateObject().Select(property => property.Name).ShouldBe(
            ["event", "item", "script", "runner", "environment", "requires", "secrets", "affected", "reason"],
            ignoreOrder: true);
        document.RootElement.GetProperty("stages").GetProperty("3").GetArrayLength().ShouldBe(0);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("x")]
    [InlineData("""{ "schema": 1, "context": { "kind": "push" }, "head": null }""")]
    [InlineData("""{ "schema": 2, "context": { "kind": "push" }, "head": "a" }""")]
    [InlineData("""{ "schema": 1, "context": { "kind": "push" }, "head": "a", "stages": { "1": null } }""")]
    [InlineData("""{ "schema": 1, "context": { "kind": "push" }, "head": "a", "stages": { "1": [null] } }""")]
    public void AnotherFileIsNoPlan(string json)
    {
        Should.Throw<TriggerException>(() => TriggerPlanSerializer.Deserialize(json));
    }

    private static TriggerPlan CreatePlan()
    {
        return new PlanScenario(
                """
                {
                  "triggers": { "events": {
                    "verify": { "stage": 1, "on": [{ "pullRequest": {} }] },
                    "deploy": { "stage": 3, "on": [{ "push": {} }] }
                  } },
                  "items": [{ "path": "src/A", "events": { "verify": {}, "deploy": {} } }]
                }
                """)
            .WithFile("src/A/App/App.csproj", Projects.Referencing("../Lib/Lib.csproj"))
            .WithFile("src/A/Lib/Lib.csproj", Projects.Referencing())
            .WithCommit("feat: x", "src/A/Lib/Lib.cs")
            .WithCommit("ci: y\n\nMrepo-Trigger: verify src/X", "readme.md")
            .CreatePlan();
    }
}
