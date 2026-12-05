namespace _42.Testing.UI.Automation.Runtime.Recording.Terminal;

// The timeline of a terminal recording: the composition's steps and events moved by offsetMs, the time on the video at
// which the rendering started the composition's clock (0 without a video). The steps are the scope's (input.Steps), in
// the order of the composition's step markers; the last step of a test that did not pass is Failed. A step's title and
// expected result pass through redact (the scope's), as the page's timeline does.
public static class TerminalTimeline
{
    public static RecordingTimeline Build(TerminalComposition composition, TimelineInput input, double offsetMs, double videoDurationMs, Func<string?, string>? redact = null)
    {
        ArgumentNullException.ThrowIfNull(composition);
        ArgumentNullException.ThrowIfNull(input);
        var mask = redact ?? (text => text ?? string.Empty);

        var end = offsetMs + composition.DurationMs;
        var perStep = Enumerable.Range(0, input.Steps.Count).Select(_ => new List<TimelineEvent>()).ToList();
        var outside = new List<TimelineEvent>();
        foreach (var item in composition.Events)
        {
            var moved = item.Event with { StartMs = item.Event.StartMs + offsetMs, EndMs = item.Event.EndMs + offsetMs };
            if (item.Step is { } step && step < perStep.Count)
            {
                perStep[step].Add(moved);
            }
            else
            {
                outside.Add(moved);
            }
        }

        var failed = input.Outcome is not (TestOutcome.Passed or TestOutcome.Skipped);
        var steps = new List<TimelineStep>(input.Steps.Count);
        for (var index = 0; index < input.Steps.Count; index++)
        {
            var recorded = input.Steps[index];
            var start = index < composition.StepStarts.Count ? composition.StepStarts[index] + offsetMs : end;
            var stop = index + 1 < composition.StepStarts.Count ? composition.StepStarts[index + 1] + offsetMs : end;
            steps.Add(new TimelineStep(
                recorded.Index,
                recorded.CaseStep,
                mask(recorded.Title),
                recorded.Expected is null ? null : mask(recorded.Expected),
                start,
                Math.Max(start, stop),
                failed && index == input.Steps.Count - 1 ? TestOutcome.Failed.ToString() : TestOutcome.Passed.ToString(),
                perStep[index]));
        }

        var test = input.Test;
        return new RecordingTimeline(
            RecordingTimeline.SchemaName,
            new TimelineTest(test.Id, test.ClassName, test.MethodName, test.DisplayName, input.Cases ?? [.. test.Cases.Select(link => new TimelineCase(link.System, link.Id))], input.SourceHash, input.Source),
            input.Run,
            new TimelineVideo(input.VideoFile, Math.Round(Math.Max(videoDurationMs, end), 1), input.Size),
            input.Outcome.ToString(),
            steps,
            outside);
    }
}
