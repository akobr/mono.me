using _42.Testing.UI.Automation.Review.Anthropic.UnitTests.Fakes;

namespace _42.Testing.UI.Automation.Review.Anthropic.UnitTests;

public sealed class ReviewPromptTests
{
    [Fact]
    public void Brief_HasTheCaseStepsAndWhatTheTestDidPerStep()
    {
        var brief = ReviewPrompt.Brief(Requests.Page());

        brief.ShouldContain("The test drives a web application in a browser");
        brief.ShouldContain("<case>\nCase 112: Filters build the query on a phone\n".Replace("\n", Environment.NewLine));
        brief.ShouldContain("Step 2" + Environment.NewLine + "  Action: Pick the type \"Subject\"" + Environment.NewLine + "  Expected: The URL gets q=type:sbt");
        brief.ShouldContain("Before its first step (preparation, not part of any case step):");
        brief.ShouldContain("  ✔ verification: the user menu is visible");
        brief.ShouldContain("Test step \"Click \"Filters\"\" (narrates case step 1), Passed:");
        brief.ShouldContain("  action: click button \"Filters\"");
        brief.ShouldContain("  ✔ verification: dialog \"Filters\" is visible" + Environment.NewLine + "      because: the sheet opens");
        brief.ShouldContain("Test step \"Pick the type\" (narrates case step 2), Passed:" + Environment.NewLine + "  action: click option \"Subject\"" + Environment.NewLine + "  (no verification in this step)");
        brief.ShouldContain("Test step \"Clean up\" (narrates no step of the case), Passed:" + Environment.NewLine + "  (no action and no verification)");
        brief.ShouldContain("Case steps the test does not narrate: 3.");
        brief.ShouldEndWith("</recording>" + Environment.NewLine);
    }

    [Fact]
    public void Brief_OfATerminal_SaysTheActionsAreCommandLines()
    {
        var brief = ReviewPrompt.Brief(Requests.Page(RecordingMedium.Terminal));

        brief.ShouldStartWith("The test drives a command-line tool in a terminal");
    }

    // The preconditions of a case (e.g. a case file's ## Preconditions) follow its title, on one line; a case without
    // them has no such line.
    [Fact]
    public void Brief_HasTheCasePreconditions_WhenItHasThem()
    {
        var request = Requests.Page();
        var withPreconditions = request with { Case = request.Case with { Preconditions = "A type schema of `unt`\nthat requires `req`." } };

        ReviewPrompt.Brief(withPreconditions).ShouldContain("Case 112: Filters build the query on a phone" + Environment.NewLine + "Preconditions: A type schema of `unt` that requires `req`." + Environment.NewLine + "Step 1");
        ReviewPrompt.Brief(request).ShouldNotContain("Preconditions:");
    }

    [Fact]
    public void Brief_PutsMultilineTextsOnOneLine_AndCutsLongErrors()
    {
        var request = Requests.Page() with
        {
            Steps = [new ReviewedStep(1, "Two\nlines", "Failed", [new ReviewedEvent(true, "a\r\nb", false, Error: new string('x', 500))])],
        };

        var brief = ReviewPrompt.Brief(request);

        brief.ShouldContain("Test step \"Two lines\" (narrates case step 1), Failed:");
        brief.ShouldContain("  ✘ verification: a b");
        brief.ShouldContain("      error: " + new string('x', ReviewPrompt.MaxValueLength - 1) + "…");
    }

    [Fact]
    public void Schema_IsAStrictObjectOfASummaryAndSteps()
    {
        ReviewPrompt.Schema["type"].GetString().ShouldBe("object");
        ReviewPrompt.Schema["additionalProperties"].GetBoolean().ShouldBeFalse();
        var step = ReviewPrompt.Schema["properties"].GetProperty("steps").GetProperty("items");
        step.GetProperty("additionalProperties").GetBoolean().ShouldBeFalse();
        step.GetProperty("properties").GetProperty("verdict").GetProperty("enum").EnumerateArray().Select(item => item.GetString())
            .ShouldBe(["covered", "partial", "uncovered", "no-expectation"]);
    }

    [Fact]
    public void Parse_ReadsTheVerdictsEvidenceAndGaps()
    {
        const string answer = """
            {
              "summary": "  Step 1 is backed; step 2 never checks the URL.  ",
              "steps": [
                { "number": 2, "verdict": "uncovered", "evidence": [], "gaps": ["Nothing checks that the URL gets q=type:sbt"] },
                { "number": 1, "verdict": "covered", "evidence": ["dialog \"Filters\" is visible"], "gaps": [] },
                { "number": 3, "verdict": "uncovered", "evidence": [], "gaps": [] }
              ]
            }
            """;

        var review = ReviewPrompt.Parse(answer, Requests.Case);

        review.Summary.ShouldBe("Step 1 is backed; step 2 never checks the URL.");
        review.Steps.Select(step => step.Number).ShouldBe([1, 2, 3]);
        review.Steps[0].ShouldBe(new StepReview(1, StepVerdict.Covered, review.Steps[0].Evidence, review.Steps[0].Gaps));
        review.Steps[0].Evidence.ShouldBe(["dialog \"Filters\" is visible"]);
        review.Steps[1].Verdict.ShouldBe(StepVerdict.Uncovered);
        review.Steps[1].Gaps.ShouldBe(["Nothing checks that the URL gets q=type:sbt"]);
    }

    [Fact]
    public void Parse_DropsUnknownStepsRepeatsAndVerdicts_AndCapsTheTexts()
    {
        var many = string.Join(", ", Enumerable.Range(1, 15).Select(index => $"\"gap {index}\""));
        var answer = $$"""
            {
              "summary": "{{new string('s', 1200)}}",
              "steps": [
                { "number": 9, "verdict": "covered", "evidence": [], "gaps": [] },
                { "number": 1, "verdict": "brilliant", "evidence": [], "gaps": [] },
                { "number": 2, "verdict": "partial", "evidence": ["{{new string('e', 450)}}", "", 7], "gaps": [{{many}}] },
                { "number": 2, "verdict": "covered", "evidence": [], "gaps": [] },
                { "verdict": "covered" }
              ]
            }
            """;

        var review = ReviewPrompt.Parse(answer, Requests.Case);

        review.Steps.Count.ShouldBe(1);
        review.Steps[0].Number.ShouldBe(2);
        review.Steps[0].Verdict.ShouldBe(StepVerdict.Partial);
        review.Steps[0].Evidence.ShouldBe([new string('e', ReviewPrompt.MaxItemLength - 1) + "…"]);
        review.Steps[0].Gaps.Count.ShouldBe(ReviewPrompt.MaxItems);
        review.Summary.Length.ShouldBe(ReviewPrompt.MaxSummaryLength);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("{\"summary\": \"x\"}")]
    public void Parse_OfAnAnswerWithoutSteps_Throws(string answer)
    {
        Should.Throw<RecordingReviewException>(() => ReviewPrompt.Parse(answer, Requests.Case));
    }
}
