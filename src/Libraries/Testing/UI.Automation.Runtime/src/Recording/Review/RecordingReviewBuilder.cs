using System.Globalization;

namespace _42.Testing.UI.Automation.Runtime.Recording.Review;

// The QA review of a recorded test against one of its cases: the reviewer's request from the timeline, and the review of
// the case from the checks that need no model and the reviewer's verdicts. The checks decide what a reviewer cannot
// change: a case step the test does not narrate stays not-narrated, a step with no expected result promises nothing
// (no-expectation), and a narrated step without a verification is uncovered.
public static class RecordingReviewBuilder
{
    public const string NotNarratedCheck = "The test does not narrate this step.";
    public const string NoVerificationCheck = "The step makes no verification.";

    // Every text that leaves for the reviewer goes through redact (the scope's), so a registered secret in a step's
    // title, the test's id and names, the case's id or its text (its preconditions too) is masked before it is sent; the case's link is left
    // out (no reviewer needs it, and a configured template may hold anything).
    public static RecordingReviewRequest Request(TestIdentity test, RecordingMedium medium, TestCaseDetails details, RecordingTimeline timeline, Func<string?, string>? redact = null)
    {
        ArgumentNullException.ThrowIfNull(test);
        ArgumentNullException.ThrowIfNull(details);
        ArgumentNullException.ThrowIfNull(timeline);

        var mask = redact ?? (text => text ?? string.Empty);
        string? Optional(string? text) => text is null ? null : mask(text);
        ReviewedEvent EventOf(TimelineEvent item) => new(item.IsVerification, mask(item.Text), item.Passed, Optional(item.Because), Optional(item.Value), Optional(item.Error));

        return new RecordingReviewRequest(
            test with
            {
                Id = mask(test.Id),
                DisplayName = mask(test.DisplayName),
                ClassName = mask(test.ClassName),
                MethodName = mask(test.MethodName),
                Cases = [.. test.Cases.Select(link => link with { Id = mask(link.Id) })],
            },
            medium,
            details with
            {
                Id = mask(details.Id),
                Title = Optional(details.Title),
                Url = null,
                Steps = [.. details.Steps.Select(step => step with { Action = mask(step.Action), ExpectedResult = Optional(step.ExpectedResult) })],
                Preconditions = Optional(details.Preconditions),
            },
            [.. timeline.Events.Select(EventOf)],
            [.. timeline.Steps.Select(step => new ReviewedStep(step.CaseStep, mask(step.Title), step.Outcome, [.. step.Events.Select(EventOf)]))]);
    }

    // Whether a reviewer has anything to judge: a narrated step with an expected result and a verification.
    public static bool NeedsReviewer(TestCaseDetails details, RecordingTimeline timeline)
    {
        ArgumentNullException.ThrowIfNull(details);
        ArgumentNullException.ThrowIfNull(timeline);

        return details.Steps.Any(step => !string.IsNullOrWhiteSpace(step.ExpectedResult)
            && timeline.Steps.Any(narrated => narrated.CaseStep == step.Number && narrated.Events.Any(item => item.IsVerification)));
    }

    // The review of a case, named by the case's own id (an alias of the link resolved to it). Reviewed: the reviewer's
    // verdicts (null for the checks only); error: why they are missing.
    public static CaseReview Review(TestCaseDetails details, TestCaseLink link, TimelineCase? timelineCase, RecordingTimeline timeline, RecordingReview? reviewed, string? error)
    {
        ArgumentNullException.ThrowIfNull(details);
        ArgumentNullException.ThrowIfNull(link);
        ArgumentNullException.ThrowIfNull(timeline);

        var steps = new List<CaseStepReview>(details.Steps.Count);
        foreach (var caseStep in details.Steps.OrderBy(step => step.Number))
        {
            var narrated = timeline.Steps.Where(step => step.CaseStep == caseStep.Number).ToList();
            var verifications = narrated.SelectMany(step => step.Events).Where(item => item.IsVerification).ToList();
            var failed = verifications.Count(item => !item.Passed);
            var hasExpected = !string.IsNullOrWhiteSpace(caseStep.ExpectedResult);

            var checks = new List<string>();
            if (narrated.Count == 0)
            {
                checks.Add(NotNarratedCheck);
            }
            else if (verifications.Count == 0)
            {
                checks.Add(NoVerificationCheck);
            }

            if (failed > 0)
            {
                checks.Add(string.Create(CultureInfo.InvariantCulture, $"{failed} of its verifications failed."));
            }

            var judged = reviewed?.Steps.FirstOrDefault(step => step.Number == caseStep.Number);
            var stepVerdict = StepVerdictOf(narrated.Count > 0, hasExpected, verifications.Count, judged);

            steps.Add(new CaseStepReview(
                caseStep.Number,
                caseStep.Action,
                hasExpected ? caseStep.ExpectedResult : null,
                narrated.Count > 0,
                verifications.Count,
                failed,
                stepVerdict,
                judged?.Evidence ?? [],
                judged?.Gaps ?? [],
                checks));
        }

        var numbers = details.Steps.Select(step => step.Number).ToHashSet();
        var extra = timeline.Steps
            .Where(step => step.CaseStep is not { } number || !numbers.Contains(number))
            .Select(step => new ExtraStep(step.CaseStep, step.Title))
            .ToList();

        var counts = new ReviewCounts(
            steps.Count,
            steps.Count(step => step.Verdict == StepVerdicts.Covered),
            steps.Count(step => step.Verdict == StepVerdicts.Partial),
            steps.Count(step => step.Verdict == StepVerdicts.Uncovered),
            steps.Count(step => step.Verdict == StepVerdicts.NotNarrated),
            steps.Count(step => step.Verdict == StepVerdicts.NoExpectation),
            steps.Count(step => step.Verdict == StepVerdicts.Unreviewed));

        var verdict = CaseVerdictOf(steps);

        var summary = reviewed?.Summary is { Length: > 0 } said ? said : SummaryOf(steps, verdict);
        return new CaseReview(
            link.System ?? timelineCase?.System,
            details.Id,
            details.Title ?? timelineCase?.Title,
            details.Url?.AbsoluteUri ?? timelineCase?.Url,
            verdict,
            summary,
            counts,
            steps,
            extra,
            reviewed is null ? error : null,
            reviewed?.Model);
    }

    // The review of a case whose steps could not be read: nothing to compare.
    public static CaseReview Unreadable(TestCaseLink link, TimelineCase? timelineCase)
    {
        ArgumentNullException.ThrowIfNull(link);

        return new CaseReview(
            link.System ?? timelineCase?.System,
            link.Id,
            timelineCase?.Title,
            timelineCase?.Url,
            CaseVerdicts.Unreviewed,
            "The case's steps could not be read, so the recording was not compared with them.",
            new ReviewCounts(0, 0, 0, 0, 0, 0, 0),
            [],
            [],
            "The case's steps could not be read (is the case's system configured, e.g. Reporting:Testiny?).");
    }

    // The checks decide first: a step the test does not narrate, a step that promises nothing, a step without a
    // verification; the reviewer's verdict then, when it judged the step. Only the checks decide that a step promises
    // nothing (an empty expected result): a reviewer's no-expectation for a step that has one leaves it unreviewed.
    internal static string StepVerdictOf(bool narrated, bool hasExpected, int verifications, StepReview? judged)
    {
        if (!narrated)
        {
            return StepVerdicts.NotNarrated;
        }

        if (!hasExpected)
        {
            return StepVerdicts.NoExpectation;
        }

        if (verifications == 0)
        {
            return StepVerdicts.Uncovered;
        }

        return judged is null || judged.Verdict == StepVerdict.NoExpectation ? StepVerdicts.Unreviewed : StepVerdicts.Of(judged.Verdict);
    }

    internal static string CaseVerdictOf(IReadOnlyList<CaseStepReview> steps)
    {
        if (steps.Count == 0)
        {
            return CaseVerdicts.Unreviewed;
        }

        if (steps.Any(step => StepVerdicts.IsGap(step.Verdict)))
        {
            return CaseVerdicts.Gaps;
        }

        return steps.All(step => step.Verdict is StepVerdicts.Covered or StepVerdicts.NoExpectation) ? CaseVerdicts.Covered : CaseVerdicts.Unreviewed;
    }

    // The summary when no reviewer wrote one: the steps with gaps by kind, else what the verdicts say (backed, nothing to
    // check, or not judged).
    internal static string SummaryOf(IReadOnlyList<CaseStepReview> steps, string verdict)
    {
        if (steps.Count == 0)
        {
            return "The case has no steps to review.";
        }

        var notNarrated = steps.Where(step => step.Verdict == StepVerdicts.NotNarrated).Select(step => step.Number).ToList();
        var noVerification = steps.Where(step => step.Verdict == StepVerdicts.Uncovered && step.Verifications == 0).Select(step => step.Number).ToList();
        var notBacked = steps.Where(step => step.Verdict == StepVerdicts.Uncovered && step.Verifications > 0).Select(step => step.Number).ToList();
        var partial = steps.Where(step => step.Verdict == StepVerdicts.Partial).Select(step => step.Number).ToList();
        var parts = new List<string>();
        if (notNarrated.Count > 0)
        {
            parts.Add($"the test does not narrate {StepList(notNarrated)}");
        }

        if (noVerification.Count > 0)
        {
            parts.Add($"{StepList(noVerification)} {(noVerification.Count == 1 ? "makes" : "make")} no verification");
        }

        if (notBacked.Count > 0)
        {
            parts.Add($"the verifications of {StepList(notBacked)} do not back {(notBacked.Count == 1 ? "its" : "their")} expected result");
        }

        if (partial.Count > 0)
        {
            parts.Add($"{StepList(partial)} {(partial.Count == 1 ? "is" : "are")} only partly backed");
        }

        if (parts.Count > 0)
        {
            var text = string.Join("; ", parts);
            return char.ToUpperInvariant(text[0]) + text[1..] + ".";
        }

        if (verdict == CaseVerdicts.Covered)
        {
            return steps.Any(step => step.Verdict == StepVerdicts.Covered)
                ? "Every step that promises something is backed by its verifications."
                : "Every step of the case is narrated, and no step promises anything to check.";
        }

        // No gap and not covered: some steps make verifications that no reviewer judged; name those, not every step.
        var unjudged = steps.Where(step => step.Verdict == StepVerdicts.Unreviewed).Select(step => step.Number).ToList();
        if (unjudged.Count == 0)
        {
            return "No step has a gap.";
        }

        var judgedPart = steps.Any(step => step.Verdict == StepVerdicts.Covered) ? "The steps a reviewer judged are backed; " : string.Empty;
        var unjudgedPart = $"no reviewer judged whether the verifications of {StepList(unjudged)} back {(unjudged.Count == 1 ? "its expected result" : "their expected results")}.";
        return judgedPart.Length > 0 ? judgedPart + unjudgedPart : char.ToUpperInvariant(unjudgedPart[0]) + unjudgedPart[1..];
    }

    private static string StepList(IReadOnlyList<int> numbers)
    {
        return numbers.Count == 1
            ? string.Create(CultureInfo.InvariantCulture, $"step {numbers[0]}")
            : $"steps {string.Join(", ", numbers.Take(numbers.Count - 1).Select(number => number.ToString(CultureInfo.InvariantCulture)))} and {numbers[^1].ToString(CultureInfo.InvariantCulture)}";
    }
}
