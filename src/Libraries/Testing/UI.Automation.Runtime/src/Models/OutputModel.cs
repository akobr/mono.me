using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using _42.Testing.UI.Automation.Runtime.Data;
using _42.Testing.UI.Automation.Runtime.Recording;
using _42.Testing.UI.Automation.Runtime.Settings;
using Microsoft.Playwright;

namespace _42.Testing.UI.Automation.Runtime.Models;

// The output model of an attempt (TestScope.Output): per step what the product answered, as observations by name. Its
// kinds: command (a run's exit code and its stdout and stderr, or its screen), aria (a snapshot's lines), url (a page's
// path), value (any value as JSON), and http and mcp (a call of a client of TestScope.CreateHttpClient); each with error
// in place of its data when it failed.
// An observation goes to the step that is current at the call and stays raw until Build, which applies everything once
// at the end, in this order: Redact, the placeholders, <time> and <guid>, the suite's patterns (Output:Normalize), the
// split into lines, the cuts (Output:MaxLines, Output:MaxValueLength). So a secret or a name registered late applies
// to every step. With Output:Enabled off, and in a scope that is not recorded (the target check), every call returns at
// once; after Close (TestScope.CompleteStepsAsync) observations and steps are ignored. Thread-safe.
public sealed partial class OutputModel
{
    public const string PreparationTitle = "Preparation";

    internal const string PageObservation = "page";

    internal const string UrlObservation = "url";

    private const int MaxNameLength = 120;
    private const int CutNameLength = 111;
    private const int MaxErrorLength = 200;
    private const string Ellipsis = "…";

    private static readonly TimeSpan PatternTimeout = TimeSpan.FromSeconds(1);

    // The web defaults, enums as names, the relaxed encoder.
    private static readonly JsonSerializerOptions ValueOptions = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly object gate = new();
    private readonly OutputSettings settings;
    private readonly bool enabled;
    private readonly TimeProvider timeProvider;
    private readonly Action<string>? warn;
    private readonly List<StepEntry> steps = [new StepEntry(0, null, PreparationTitle)];
    private bool closed;
    private bool warnedClosed;
    private IReadOnlyList<OutputStep>? built;

    // enabled: Output:Enabled and a scope that is recorded; warn: where the first observation after Close is logged.
    internal OutputModel(OutputSettings settings, bool enabled, TimeProvider timeProvider, Action<string>? warn = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(timeProvider);

        this.settings = settings;
        this.enabled = enabled && settings.Enabled;
        this.timeProvider = timeProvider;
        this.warn = warn;
    }

    // Whether the model keeps anything: Output:Enabled in a scope that is recorded.
    public bool IsEnabled => enabled;

    // Whether the steps ended (Close): later observations are ignored.
    public bool IsClosed
    {
        get
        {
            lock (gate)
            {
                return closed;
            }
        }
    }

    // An observation of the kind value: the value as JSON, serialized at once (the web defaults, enums as names), a
    // JsonNode as a copy; a string of several lines becomes its lines. Throws for an empty name, and for an ILocator or a
    // Task as the value (use ObserveAsync; await it), also while the model is off, so a test behaves the same in every
    // profile. Any other value is never an exception: what cannot be serialized records its error.
    public void Observe(string name, object? value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (value is ILocator)
        {
            throw new ArgumentException("An ILocator is observed by its ARIA snapshot: use ObserveAsync.", nameof(value));
        }

        if (value is Task or ValueTask || value?.GetType() is { IsGenericType: true } type && type.GetGenericTypeDefinition() == typeof(ValueTask<>))
        {
            throw new ArgumentException("A task is no value: await it, then observe its result.", nameof(value));
        }

        if (!enabled)
        {
            return;
        }

        Add(CurrentStep(warns: true), name, Serialize(value));
    }

    // The ARIA snapshot of the locator (kind aria), also without Output:AriaSnapshots: its first match, with the values
    // of its password fields masked; a locator that matches nothing records its error.
    public async Task ObserveAsync(string name, ILocator locator)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(locator);
        if (!enabled || CurrentStep(warns: true) is not { } step)
        {
            return;
        }

        var reading = await AriaSnapshots.ReadLocatorAsync(locator, timeProvider);
        Add(step, name, reading.Error is { } error ? new RawError("aria", error) : new RawAria(reading.Snapshot ?? string.Empty));
    }

    // A finished run of a command, named by its command line. After Close it is ignored without a warning: the clean-up
    // of many tests runs commands.
    public void ObserveCommand(CommandOutput command)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (!enabled)
        {
            return;
        }

        Add(CurrentStep(warns: false), string.IsNullOrWhiteSpace(command.CommandLine) ? "command" : command.CommandLine, new RawCommand(command));
    }

    // Adds an observation of a call to the current step: value is the observation itself, with its kind. It stays raw, as
    // every observation, and Build applies the rules at the end: Redact, the placeholders, the patterns, the lines, the
    // limits. The model keeps value as it is given. After Close it is ignored without a warning, as a command: a call
    // whose answer comes after the last step is no fault of the test.
    internal void ObserveCall(string name, JsonObject value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(value);
        if (!JsonStrings.TryGetString(value["kind"], out var kind) || string.IsNullOrWhiteSpace(kind))
        {
            throw new ArgumentException("An observation of a call has its kind as a string.", nameof(value));
        }

        if (!enabled)
        {
            return;
        }

        Add(CurrentStep(warns: false), name, new RawCall(kind, value));
    }

    // The next step of the test opens; its observations follow.
    internal void Step(RecordedStep step)
    {
        ArgumentNullException.ThrowIfNull(step);
        if (!enabled)
        {
            return;
        }

        lock (gate)
        {
            if (!closed)
            {
                steps.Add(new StepEntry(step.Index, step.CaseStep, step.Title));
            }
        }
    }

    // The snapshot of the scope's page at the end of a step (Output:AriaSnapshots): page, its lines or its error, and url,
    // its path. Nothing, and no call to Playwright, with the snapshots off.
    internal async Task ObservePageAsync(IPage page)
    {
        ArgumentNullException.ThrowIfNull(page);
        if (!enabled || !settings.AriaSnapshots || CurrentStep(warns: false) is not { } step)
        {
            return;
        }

        var reading = await AriaSnapshots.ReadPageAsync(page, settings.AriaRoot, timeProvider);
        Add(step, PageObservation, reading.Error is { } error ? new RawError("aria", error) : new RawAria(reading.Snapshot ?? string.Empty));

        string path;
        try
        {
            path = AriaSnapshots.PathOf(page.Url);
        }
        catch (Exception exception)
        {
            Add(step, UrlObservation, new RawError("url", AriaSnapshots.ErrorOf(exception)));
            return;
        }

        Add(step, UrlObservation, new RawUrl(path));
    }

    internal void Close()
    {
        lock (gate)
        {
            closed = true;
        }
    }

    // The steps as output.json has them: the preparation (index 0) only when it has observations, every later step also
    // when it is empty. Built once; later calls return the same steps.
    internal IReadOnlyList<OutputStep> Build(Func<string?, string> redact, PlaceholderMap placeholders)
    {
        ArgumentNullException.ThrowIfNull(redact);
        ArgumentNullException.ThrowIfNull(placeholders);

        List<(StepEntry Step, List<Observation> Observations)> copy;
        lock (gate)
        {
            if (built is not null)
            {
                return built;
            }

            copy = [.. steps.Select(step => (step, step.Observations.ToList()))];
        }

        var patterns = settings.Normalize
            .Select(normalizer => (Pattern: new Regex(normalizer.Pattern, RegexOptions.CultureInvariant, PatternTimeout), normalizer.Replacement))
            .ToList();
        var builder = new Builder(redact, placeholders, patterns, Math.Max(1, settings.MaxLines), Math.Max(1, settings.MaxValueLength));

        var result = new List<OutputStep>();
        foreach (var (step, observations) in copy)
        {
            if (step.Index == 0 && observations.Count == 0)
            {
                continue;
            }

            var observed = new JsonObject();
            foreach (var observation in observations)
            {
                observed[builder.Unique(observed, builder.Name(observation.Name))] = builder.Data(observation.Data);
            }

            result.Add(new OutputStep(step.Index, step.CaseStep, builder.Title(step.Title), observed));
        }

        lock (gate)
        {
            return built ??= result;
        }
    }

    [GeneratedRegex(@"\d{4}-\d{2}-\d{2}T\d{2}:\d{2}(:\d{2}(\.\d+)?)?(Z|[+-]\d{2}:?\d{2})?", RegexOptions.CultureInvariant)]
    private static partial Regex TimePattern();

    [GeneratedRegex(@"(?<![0-9A-Za-z])[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12}(?![0-9A-Za-z])", RegexOptions.CultureInvariant)]
    private static partial Regex GuidPattern();

    private static Raw Serialize(object? value)
    {
        try
        {
            return value switch
            {
                null => new RawValue(null),
                JsonNode node => new RawValue(node.DeepClone()),
                _ => new RawValue(JsonSerializer.SerializeToNode(value, value.GetType(), ValueOptions)),
            };
        }
        catch (Exception exception)
        {
            return new RawError("value", AriaSnapshots.ErrorOf(exception));
        }
    }

    // The step that is current; null after Close, when the first observation of the test (warns) logs a warning.
    private StepEntry? CurrentStep(bool warns)
    {
        bool first;
        lock (gate)
        {
            if (!closed)
            {
                return steps[^1];
            }

            first = warns && !warnedClosed;
            warnedClosed |= warns;
        }

        if (first)
        {
            warn?.Invoke("an observation after the end of the test's steps is ignored (does the test go on after its end?).");
        }

        return null;
    }

    private void Add(StepEntry? step, string name, Raw data)
    {
        if (step is null)
        {
            return;
        }

        lock (gate)
        {
            if (!closed)
            {
                step.Observations.Add(new Observation(name, data));
            }
        }
    }

    private abstract record Raw;

    private sealed record RawValue(JsonNode? Value) : Raw;

    private sealed record RawError(string Kind, string Error) : Raw;

    private sealed record RawCommand(CommandOutput Command) : Raw;

    private sealed record RawAria(string Snapshot) : Raw;

    private sealed record RawUrl(string Path) : Raw;

    private sealed record RawCall(string Kind, JsonObject Value) : Raw;

    private sealed record Observation(string Name, Raw Data);

    private sealed record StepEntry(int Index, int? CaseStep, string Title)
    {
        public List<Observation> Observations { get; } = [];
    }

    // The rules of Build for one model.
    private sealed class Builder(
        Func<string?, string> redact,
        PlaceholderMap placeholders,
        IReadOnlyList<(Regex Pattern, string Replacement)> patterns,
        int maxLines,
        int maxValueLength)
    {
        // Redact, the placeholders, <time> and <guid>, the suite's patterns.
        public string Text(string text)
        {
            var result = placeholders.Normalize(redact(text));
            result = TimePattern().Replace(result, "<time>");
            result = GuidPattern().Replace(result, "<guid>");
            foreach (var (pattern, replacement) in patterns)
            {
                result = pattern.Replace(result, replacement);
            }

            return result;
        }

        public string Title(string title)
        {
            try
            {
                return OneLine(Text(title));
            }
            catch (RegexMatchTimeoutException)
            {
                return OneLine(redact(title));
            }
        }

        // Trimmed, normalized, one line; over 120 characters the first 111, … and the hash of the whole name.
        public string Name(string name)
        {
            string normalized;
            try
            {
                normalized = OneLine(Text(name.Trim()));
            }
            catch (RegexMatchTimeoutException)
            {
                normalized = OneLine(redact(name.Trim()));
            }

            return normalized.Length <= MaxNameLength
                ? normalized
                : $"{normalized[..CutNameLength]}{Ellipsis}{StableHash.Fnv1a32(normalized).ToString("x8", CultureInfo.InvariantCulture)}";
        }

        // The name, or with " #2", " #3" when the step has it already.
        public string Unique(JsonObject observations, string name)
        {
            var unique = name;
            for (var occurrence = 2; observations.ContainsKey(unique); occurrence++)
            {
                unique = $"{name} #{occurrence}";
            }

            return unique;
        }

        public JsonObject Data(Raw data)
        {
            var kind = data switch
            {
                RawCommand => "command",
                RawAria => "aria",
                RawUrl => "url",
                RawCall call => call.Kind,
                RawError error => error.Kind,
                _ => "value",
            };

            try
            {
                return DataOf(kind, data);
            }
            catch (Exception exception)
            {
                return new JsonObject { ["kind"] = kind, ["error"] = Error(AriaSnapshots.ErrorOf(exception)) };
            }
        }

        private static string OneLine(string text)
        {
            return WithNewLines(text).Replace('\n', ' ').Trim();
        }

        // Split at \r\n, \n and \r, without one empty line at the end.
        private static List<string> LinesOf(string text)
        {
            var lines = WithNewLines(text).Split('\n').ToList();
            if (lines.Count > 0 && lines[^1].Length == 0)
            {
                lines.RemoveAt(lines.Count - 1);
            }

            return lines;
        }

        // \r\n and \r as \n. Not ReplaceLineEndings, which also ends a line at a form feed, NEL, LS and PS: a text with
        // them would get lines its product never printed.
        private static string WithNewLines(string text)
        {
            return text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        }

        private JsonObject DataOf(string kind, Raw data)
        {
            var truncated = 0;
            var observation = new JsonObject { ["kind"] = kind };
            switch (data)
            {
                case RawError error:
                    observation["error"] = Error(error.Error);
                    break;
                case RawCommand { Command: var command }:
                    observation["exitCode"] = command.ExitCode;
                    if (command.Screen is { } screen)
                    {
                        AddLines(observation, "screen", screen, ref truncated);
                    }
                    else
                    {
                        AddLines(observation, "stdout", command.StdOut, ref truncated);
                        AddLines(observation, "stderr", command.StdErr, ref truncated);
                    }

                    break;
                case RawAria aria:
                    observation["aria"] = Lines(LinesOf(Text(aria.Snapshot)), ref truncated);
                    break;
                case RawUrl url:
                    observation["url"] = Cut(OneLine(Text(url.Path)));
                    break;
                case RawValue value:
                    observation["value"] = Shape(JsonStrings.Map(value.Value, Text, JsonStrings.Numbered), ref truncated);
                    break;
                case RawCall call:
                    // Each member but the kind as a value: a text of several lines becomes its lines; error as any error.
                    foreach (var (key, member) in call.Value)
                    {
                        if (key == "kind")
                        {
                            continue;
                        }

                        observation[key] = key == "error" && JsonStrings.TryGetString(member, out var error)
                            ? Error(error)
                            : Shape(JsonStrings.Map(member, Text, JsonStrings.Numbered), ref truncated);
                    }

                    break;
            }

            if (truncated > 0)
            {
                observation["truncated"] = truncated;
            }

            return observation;
        }

        // Normalized as any text; a pattern that times out on it leaves it redacted only, because Data calls this for the
        // error of that very timeout.
        private string Error(string error)
        {
            string text;
            try
            {
                text = OneLine(Text(error));
            }
            catch (RegexMatchTimeoutException)
            {
                text = OneLine(redact(error));
            }

            return text.Length > MaxErrorLength ? $"{text[..(MaxErrorLength - 1)]}{Ellipsis}" : text;
        }

        // A stream as its lines; an empty stream is left out.
        private void AddLines(JsonObject observation, string name, string? text, ref int truncated)
        {
            var lines = LinesOf(Text(text ?? string.Empty));
            if (lines.Count > 0)
            {
                observation[name] = Lines(lines, ref truncated);
            }
        }

        private JsonArray Lines(List<string> lines, ref int truncated)
        {
            var array = new JsonArray();
            foreach (var line in lines.Take(maxLines))
            {
                array.Add(Cut(line));
            }

            truncated += Math.Max(0, lines.Count - maxLines);
            return array;
        }

        // A string of several lines becomes the array of its lines; every array keeps maxLines items, every string
        // maxValueLength characters.
        private JsonNode? Shape(JsonNode? node, ref int truncated)
        {
            switch (node)
            {
                case JsonObject source:
                {
                    var shaped = new JsonObject();
                    foreach (var (key, value) in source.ToList())
                    {
                        shaped[key] = Shape(value?.DeepClone(), ref truncated);
                    }

                    return shaped;
                }

                case JsonArray source:
                {
                    var shaped = new JsonArray();
                    foreach (var item in source.Take(maxLines).ToList())
                    {
                        shaped.Add(Shape(item?.DeepClone(), ref truncated));
                    }

                    truncated += Math.Max(0, source.Count - maxLines);
                    return shaped;
                }

                default:
                    if (!JsonStrings.TryGetString(node, out var text))
                    {
                        return node;
                    }

                    var lines = LinesOf(text);
                    return lines.Count > 1 ? Lines(lines, ref truncated) : JsonValue.Create(Cut(text));
            }
        }

        private string Cut(string text)
        {
            return text.Length > maxValueLength ? $"{text[..(maxValueLength - 1)]}{Ellipsis}" : text;
        }
    }
}
