namespace _42.Testing.UI.Automation.Reporting.Repository.UnitTests;

public sealed class RepositoryCaseParserTests
{
    [Fact]
    public void Parse_TakesTheExampleOfTheSpec()
    {
        var file = RepositoryCaseParser.Parse(CaseFiles.Example, CaseFiles.ExamplePath);

        file.Problems.ShouldBeEmpty();
        file.IsValid.ShouldBeTrue();
        var testCase = file.Case.ShouldNotBeNull();
        testCase.Id.ShouldBe("SCH-TYP-06");
        testCase.Title.ShouldBe("`schema type restore --version` stores an earlier version; configurations that break it need `-f`");
        testCase.Priority.ShouldBe("Medium");
        testCase.Test.ShouldBe("SchemaRestoreTests.Schema_Restore(type)");
        testCase.Aliases.ShouldBe([new RepositoryCaseAlias("testiny", "491")]);
        testCase.Preconditions.ShouldBe("- A type schema of `unt` that requires `req` (v1), then one that does not (v2), then a `unt` configuration without `req`.");
        testCase.Steps.ShouldBe(
        [
            new TestCaseStep(1, "Run `schema type restore unt --version 1`.", "refused with exit 2 and the non-complying key; no new version."),
            new TestCaseStep(2, "Run it again with `-f`.", "version 3 is stored, with a warning."),
        ]);
        testCase.Path.ShouldBe(CaseFiles.ExamplePath);
        testCase.Folder.ShouldBe("Schemas/SchemaRestoreTests");
        testCase.FileId.ShouldBe("SCH-TYP-06");
    }

    [Fact]
    public void Parse_KeepsTheSuitesOwnKeys()
    {
        var testCase = RepositoryCaseParser.Parse(CaseFiles.Example, CaseFiles.ExamplePath).Case.ShouldNotBeNull();

        testCase.Properties.Keys.ShouldBe(["role", "modes", "covers"], ignoreOrder: true);
        testCase.Text("role").ShouldBe("Owner");
        testCase.List("modes").ShouldBe(["P"]);
        testCase.List("covers").ShouldBe(["restore", "arg0", "--version", "-f", "--force"]);
        testCase.List("role").ShouldBe(["Owner"]);
        testCase.List("missing").ShouldBeEmpty();
        testCase.Text("modes").ShouldBeNull();
    }

    [Fact]
    public void Parse_ReadsLineEndingsOfAnyKind()
    {
        var crlf = RepositoryCaseParser.Parse(CaseFiles.Example.ReplaceLineEndings("\r\n"), CaseFiles.ExamplePath);
        var lf = RepositoryCaseParser.Parse(CaseFiles.Example.ReplaceLineEndings("\n"), CaseFiles.ExamplePath);

        crlf.Problems.ShouldBeEmpty();
        lf.Problems.ShouldBeEmpty();
        crlf.Case!.Steps.ShouldBe(lf.Case!.Steps);
        crlf.Case.Preconditions.ShouldBe(lf.Case.Preconditions);
    }

    [Fact]
    public void Parse_JoinsTheLinesOfAParagraph_AndIgnoresNotesAndOtherSections()
    {
        const string text = """
            ---
            id: CASE-ONE-01
            title: A case
            ---

            # A heading for people

            Some words about the case.

            ## Steps

            1. Run `sform`
               with two lines.
               Expected: it answers
               on two lines too.

               A note of the step, which is no part of it.

               ```text
               Expected: not an expected result, it is in a fence
               ```
            2. Run it again.

            ## Notes

            1. A list that is no step.
            """;

        var file = RepositoryCaseParser.Parse(text, "One/CaseTests/CASE-ONE-01.md");

        file.Problems.ShouldBeEmpty();
        file.Case!.Steps.ShouldBe(
        [
            new TestCaseStep(1, "Run `sform` with two lines.", "it answers on two lines too."),
            new TestCaseStep(2, "Run it again.", null),
        ]);
        file.Case.Preconditions.ShouldBeNull();
        file.Case.Priority.ShouldBeNull();
        file.Case.Test.ShouldBeNull();
        file.Case.Aliases.ShouldBeEmpty();
    }

    [Fact]
    public void Parse_TakesAListOfAliasesPerSystem()
    {
        const string text = "---\nid: CASE-ONE-01\ntitle: A case\nlinks:\n  testiny: [491, 'TC-492']\n  jira: QA-7\n---\n\n## Steps\n\n1. Run it.\n";

        var file = RepositoryCaseParser.Parse(text, "CASE-ONE-01.md");

        file.Problems.ShouldBeEmpty();
        file.Case!.Aliases.ShouldBe([new RepositoryCaseAlias("testiny", "491"), new RepositoryCaseAlias("testiny", "TC-492"), new RepositoryCaseAlias("jira", "QA-7")]);
    }

    [Fact]
    public void Parse_RefusesAMissingId()
    {
        const string text = "---\ntitle: A case\n---\n\n## Steps\n\n1. Run it.\n";

        var file = RepositoryCaseParser.Parse(text, "One/CaseTests/CASE-ONE-01.md");

        file.Case.ShouldBeNull();
        var problem = file.Problems.ShouldHaveSingleItem();
        problem.Path.ShouldBe("One/CaseTests/CASE-ONE-01.md");
        problem.Message.ShouldStartWith("id is required");
        problem.ToString().ShouldStartWith("One/CaseTests/CASE-ONE-01.md, line 2: id is required");
    }

    [Theory]
    [InlineData("id: 'two words'")]
    [InlineData("id: -SCH-06")]
    [InlineData("id: SCH/06")]
    public void Parse_RefusesAnIdThatCannotNameACase(string line)
    {
        var file = RepositoryCaseParser.Parse($"---\n{line}\ntitle: A case\n---\n\n## Steps\n\n1. Run it.\n", "CASE.md");

        file.Case.ShouldBeNull();
        file.Problems.ShouldHaveSingleItem().Message.ShouldContain("cannot name a case");
    }

    [Fact]
    public void Parse_RefusesAMissingTitle()
    {
        var file = RepositoryCaseParser.Parse("---\nid: CASE-ONE-01\n---\n\n## Steps\n\n1. Run it.\n", "CASE-ONE-01.md");

        file.Case.ShouldBeNull();
        file.Problems.ShouldHaveSingleItem().Message.ShouldStartWith("title is required");
    }

    [Fact]
    public void Parse_RefusesAGapInTheStepNumbers()
    {
        const string text = "---\nid: CASE-ONE-01\ntitle: A case\n---\n\n## Steps\n\n1. Run it.\n   Expected: it works.\n3. Run it again.\n";

        var file = RepositoryCaseParser.Parse(text, "CASE-ONE-01.md");

        var problem = file.Problems.ShouldHaveSingleItem();
        problem.Line.ShouldBe(10);
        problem.Message.ShouldBe("step 3 follows step 1: the steps are numbered from 1 without gaps, so this one is 2.");

        // The front matter stays, the case has no steps.
        file.Case.ShouldNotBeNull().Steps.ShouldBeEmpty();
        file.Case.Title.ShouldBe("A case");
    }

    [Fact]
    public void Parse_RefusesStepsThatDoNotStartAtOne()
    {
        var file = RepositoryCaseParser.Parse("---\nid: CASE-ONE-01\ntitle: A case\n---\n\n## Steps\n\n2. Run it.\n", "CASE-ONE-01.md");

        file.Problems.ShouldHaveSingleItem().Message.ShouldBe("the steps are numbered from 1, and the first is 2.");
    }

    [Theory]
    [InlineData("## Steps\n\nExpected: it works.\n1. Run it.\n", 8)]
    [InlineData("## Steps\n\n   Expected: it works.\n1. Run it.\n", 8)]
    public void Parse_RefusesAnExpectedLineWithoutAStep(string body, int line)
    {
        var file = RepositoryCaseParser.Parse($"---\nid: CASE-ONE-01\ntitle: A case\n---\n\n{body}", "CASE-ONE-01.md");

        var problem = file.Problems.ShouldHaveSingleItem();
        problem.Line.ShouldBe(line);
        problem.Message.ShouldStartWith("an Expected: line without a step");
        file.Case!.Steps.ShouldBeEmpty();
    }

    [Fact]
    public void Parse_RefusesAnExpectedLineThatIsNotIndented()
    {
        var file = RepositoryCaseParser.Parse("---\nid: CASE-ONE-01\ntitle: A case\n---\n\n## Steps\n\n1. Run it.\nExpected: it works.\n", "CASE-ONE-01.md");

        file.Problems.ShouldHaveSingleItem().Message.ShouldStartWith("an Expected: line that is not indented under step 1");
    }

    [Fact]
    public void Parse_RefusesASecondExpectedLineOfAStep()
    {
        var file = RepositoryCaseParser.Parse("---\nid: CASE-ONE-01\ntitle: A case\n---\n\n## Steps\n\n1. Run it.\n   Expected: it works.\n   Expected: it still works.\n", "CASE-ONE-01.md");

        file.Problems.ShouldHaveSingleItem().Message.ShouldStartWith("step 1 has a second Expected: line");
    }

    [Theory]
    [InlineData("- a\n- b", "list")]
    [InlineData("just words", "single value")]
    public void Parse_RefusesFrontMatterThatIsNotAMapping(string yaml, string kind)
    {
        var file = RepositoryCaseParser.Parse($"---\n{yaml}\n---\n\n## Steps\n\n1. Run it.\n", "CASE-ONE-01.md");

        file.Case.ShouldBeNull();
        var problem = file.Problems.ShouldHaveSingleItem();
        problem.Line.ShouldBe(2);
        problem.Message.ShouldBe($"the front matter is not a mapping of keys (key: value) but a {kind}.");
    }

    [Fact]
    public void Parse_RefusesAFileWithoutFrontMatter()
    {
        var file = RepositoryCaseParser.Parse("## Steps\n\n1. Run it.\n", "CASE-ONE-01.md");

        file.Case.ShouldBeNull();
        file.Problems.ShouldHaveSingleItem().Message.ShouldStartWith("the front matter is required");
    }

    [Fact]
    public void Parse_RefusesFrontMatterWithoutItsClosingLine()
    {
        var file = RepositoryCaseParser.Parse("---\nid: CASE-ONE-01\ntitle: A case\n\n## Steps\n\n1. Run it.\n", "CASE-ONE-01.md");

        file.Case.ShouldBeNull();
        file.Problems.ShouldHaveSingleItem().Message.ShouldBe("the front matter has no closing line ---.");
    }

    [Fact]
    public void Parse_RefusesYamlThatDoesNotParse_WithItsLine()
    {
        var file = RepositoryCaseParser.Parse("---\nid: CASE-ONE-01\ntitle: A case\ntitle: Again\n---\n\n## Steps\n\n1. Run it.\n", "CASE-ONE-01.md");

        file.Case.ShouldBeNull();
        var problem = file.Problems.ShouldHaveSingleItem();
        problem.Line.ShouldBe(4);
        problem.Message.ShouldStartWith("the front matter is not valid YAML: ");
        problem.Message.ShouldNotContain("Idx:");
    }

    [Theory]
    [InlineData("id: [a\ntitle: A case")]
    [InlineData("id: CASE-ONE-01\ntitle: a: b: c")]
    public void Parse_RefusesBrokenYaml_WithoutThrowing(string yaml)
    {
        var file = RepositoryCaseParser.Parse($"---\n{yaml}\n---\n\n## Steps\n\n1. Run it.\n", "CASE-ONE-01.md");

        file.Case.ShouldBeNull();
        file.Problems.ShouldHaveSingleItem().Message.ShouldStartWith("the front matter is not valid YAML: ");
    }

    // A list that holds itself has no end: reading its value would end the process, which no catch can stop.
    [Theory]
    [InlineData("tags: &t [*t]", "*t")]
    [InlineData("tags: &t\n  own: *t", "*t")]
    [InlineData("a: &a [x, x]\nb: [*a, *a]", "*a")]
    [InlineData("tags: *missing", "*missing")]
    public void Parse_RefusesAYamlAlias(string yaml, string alias)
    {
        var file = RepositoryCaseParser.Parse($"---\nid: CASE-ONE-01\ntitle: A case\n{yaml}\n---\n\n## Steps\n\n1. Run it.\n", "CASE-ONE-01.md");

        file.Case.ShouldBeNull();
        var problem = file.Problems.ShouldHaveSingleItem();
        problem.Line.ShouldBe(yaml.Contains('\n', StringComparison.Ordinal) ? 5 : 4);
        problem.Message.ShouldBe($"the front matter uses the YAML alias {alias}; write the value itself, or quote one that starts with *.");
    }

    // CommonMark: a closing run of # is not of the title only after a space.
    [Fact]
    public void Parse_TakesAClosingRunOfAHeading_OnlyAfterASpace()
    {
        var file = RepositoryCaseParser.Parse("---\nid: CASE-ONE-01\ntitle: A case\n---\n\n## Steps#\n\nA note.\n\n## Steps ##\n\n1. Run it.\n", "CASE-ONE-01.md");

        file.Problems.ShouldBeEmpty();
        file.Case!.Steps.ShouldHaveSingleItem().Action.ShouldBe("Run it.");
    }

    [Fact]
    public void Parse_RefusesAHeadingInsideTheSteps()
    {
        var file = RepositoryCaseParser.Parse("---\nid: CASE-ONE-01\ntitle: A case\n---\n\n## Steps\n\n1. Run it.\n\n### More\n\n2. Run it again.\n", "CASE-ONE-01.md");

        var problem = file.Problems.ShouldHaveSingleItem();
        problem.Line.ShouldBe(10);
        problem.Message.ShouldStartWith("## Steps holds one ordered list");
        file.Case!.Steps.ShouldBeEmpty();
    }

    [Fact]
    public void Parse_RefusesACaseWithoutSteps()
    {
        var withoutSection = RepositoryCaseParser.Parse("---\nid: CASE-ONE-01\ntitle: A case\n---\n\nNothing to do.\n", "CASE-ONE-01.md");
        var emptySection = RepositoryCaseParser.Parse("---\nid: CASE-ONE-01\ntitle: A case\n---\n\n## Steps\n\nNo list.\n", "CASE-ONE-01.md");

        withoutSection.Problems.ShouldHaveSingleItem().ToString().ShouldBe("CASE-ONE-01.md: ## Steps is required: one ordered list of the case's steps, numbered from 1.");
        emptySection.Problems.Select(problem => problem.Message).ShouldBe(
        [
            "## Steps holds one ordered list, numbered from 1: this line is neither a step (1. …) nor indented under one.",
            "## Steps has no step: one ordered list of the case's steps, numbered from 1 (1. …, 2. …).",
        ]);
    }

    [Fact]
    public void Parse_RefusesASectionThatIsThereTwice()
    {
        var file = RepositoryCaseParser.Parse("---\nid: CASE-ONE-01\ntitle: A case\n---\n\n## Steps\n\n1. Run it.\n\n## Steps\n\n1. Run it.\n", "CASE-ONE-01.md");

        file.Problems.ShouldHaveSingleItem().Message.ShouldBe("## Steps is there twice (line 6 and here); a case has one.");
    }

    [Fact]
    public void Parse_RefusesLinksThatAreNoMapping_AndKeepsTheCase()
    {
        var file = RepositoryCaseParser.Parse("---\nid: CASE-ONE-01\ntitle: A case\nlinks: 491\n---\n\n## Steps\n\n1. Run it.\n", "CASE-ONE-01.md");

        file.Problems.ShouldHaveSingleItem().Message.ShouldStartWith("links must be a mapping of systems");
        file.Case.ShouldNotBeNull().Aliases.ShouldBeEmpty();
        file.Case.Steps.ShouldHaveSingleItem();
    }

    [Fact]
    public void Parse_KeepsHeadingsInAFenceOfThePreconditions()
    {
        const string text = "---\nid: CASE-ONE-01\ntitle: A case\n---\n\n## Preconditions\n\n```\n## Steps\n```\n\n## Steps\n\n1. Run it.\n";

        var file = RepositoryCaseParser.Parse(text, "CASE-ONE-01.md");

        file.Problems.ShouldBeEmpty();
        file.Case!.Preconditions.ShouldBe("```\n## Steps\n```");
        file.Case.Steps.ShouldHaveSingleItem();
    }
}
