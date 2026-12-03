namespace _42.Testing.UI.Automation.Runtime.Recording;

// The timeline of a recording from its trace. The video's first frame is the end of the traced Page.screencastStart
// call, so tracing must start before the screencast; every call's time is then its trace time minus that. The steps are
// the tracing groups of TestScope.StepAsync, in order, and an event belongs to the step whose group it is nested in
// (parentId), so no time arithmetic decides it. A group whose title starts with BecauseMarker (TestScope.BecauseAsync)
// gives its sentence to the next verification. Values and errors pass through redact.
public static class TimelineBuilder
{
    public const string BecauseMarker = "Because: ";

    // Null when the trace has no Page.screencastStart: nothing to align to.
    public static RecordingTimeline? Build(TraceLog log, TimelineInput input, Func<string?, string>? redact = null)
    {
        ArgumentNullException.ThrowIfNull(log);
        ArgumentNullException.ThrowIfNull(input);
        redact ??= static text => text ?? string.Empty;

        if (log.FirstCall("screencastStart") is not { } start)
        {
            return null;
        }

        var origin = start.EndTime ?? start.StartTime;
        var stop = log.FirstCall("screencastStop");
        var last = log.Calls.Count == 0 ? origin : log.Calls.Max(call => call.EndTime ?? call.StartTime);
        var duration = Math.Max(0, (stop?.StartTime ?? last) - origin);

        double Time(double trace) => Math.Clamp(trace - origin, 0, duration);

        var groups = log.Calls.Where(call => call.Class == "Tracing" && call.Method == "tracingGroup").ToList();
        var stepGroups = groups.Where(group => group.Title?.StartsWith(BecauseMarker, StringComparison.Ordinal) != true).ToList();
        var becauses = groups.Where(group => group.Title?.StartsWith(BecauseMarker, StringComparison.Ordinal) == true).ToList();
        var stepOf = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var index = 0; index < Math.Min(stepGroups.Count, input.Steps.Count); index++)
        {
            stepOf[stepGroups[index].CallId] = index;
        }

        var byId = log.Calls.ToDictionary(call => call.CallId, StringComparer.Ordinal);
        var described = log.Calls
            .Select(call => (Call: call, Description: CallText.Describe(call, redact)))
            .Where(item => item.Description is not null)
            .ToList();

        // Each Because sentence goes to the first verification that starts after it and has none yet.
        var because = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var marker in becauses)
        {
            var next = described.FirstOrDefault(item => item.Description!.Kind == CallText.VerificationKind
                && item.Call.StartTime >= marker.StartTime
                && !because.ContainsKey(item.Call.CallId));
            if (next.Call is not null)
            {
                because[next.Call.CallId] = redact(marker.Title![BecauseMarker.Length..]);
            }
        }

        var perStep = Enumerable.Range(0, input.Steps.Count).Select(_ => new List<TimelineEvent>()).ToList();
        var outside = new List<TimelineEvent>();
        foreach (var (call, description) in described)
        {
            // A selector may hold a secret too (a locator by a value the test typed). A call the trace never saw finish (no
            // after record) did not pass, even without an error.
            var item = new TimelineEvent(
                description!.Kind,
                description.Name,
                redact(description.Target),
                redact(description.Text),
                Time(call.StartTime),
                Time(call.EndTime ?? call.StartTime),
                call.EndTime is not null && !call.Failed,
                description.Value,
                description.Expected,
                description.Negated,
                because.GetValueOrDefault(call.CallId),
                call.Error is null ? null : redact(call.Error));

            if (StepOf(call, byId, stepOf) is { } step)
            {
                perStep[step].Add(item);
            }
            else
            {
                outside.Add(item);
            }
        }

        var failed = input.Outcome is not (TestOutcome.Passed or TestOutcome.Skipped);
        var steps = new List<TimelineStep>(input.Steps.Count);
        for (var index = 0; index < input.Steps.Count; index++)
        {
            var recorded = input.Steps[index];
            var group = index < stepGroups.Count ? stepGroups[index] : null;
            var stepStart = group is null ? duration : Time(group.StartTime);
            var stepEnd = group?.EndTime is { } end
                ? Time(end)
                : index + 1 < stepGroups.Count ? Time(stepGroups[index + 1].StartTime) : duration;
            var isLast = index == input.Steps.Count - 1;
            steps.Add(new TimelineStep(
                recorded.Index,
                recorded.CaseStep,
                redact(recorded.Title),
                recorded.Expected is null ? null : redact(recorded.Expected),
                stepStart,
                Math.Max(stepStart, stepEnd),
                failed && isLast ? TestOutcome.Failed.ToString() : TestOutcome.Passed.ToString(),
                perStep[index]));
        }

        var test = input.Test;
        return new RecordingTimeline(
            RecordingTimeline.SchemaName,
            new TimelineTest(test.Id, test.ClassName, test.MethodName, test.DisplayName, input.Cases ?? [.. test.Cases.Select(link => new TimelineCase(link.System, link.Id))], input.SourceHash, input.Source),
            input.Run,
            new TimelineVideo(input.VideoFile, Math.Round(duration, 1), input.Size),
            input.Outcome.ToString(),
            steps,
            outside);
    }

    // The step of the group the call is nested in, through its parents.
    private static int? StepOf(TraceCall call, IReadOnlyDictionary<string, TraceCall> byId, IReadOnlyDictionary<string, int> stepOf)
    {
        var parent = call.ParentId;
        for (var depth = 0; parent is not null && depth < 64; depth++)
        {
            if (stepOf.TryGetValue(parent, out var step))
            {
                return step;
            }

            parent = byId.TryGetValue(parent, out var parentCall) ? parentCall.ParentId : null;
        }

        return null;
    }
}
