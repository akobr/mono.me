using System.Globalization;
using System.IO.Abstractions;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace _42.Platform.UI.Admin.AutomationTests.Checks;

// The check of the guide's examples (docs/Libraries/Testing/UI.Automation/specs/2026-12-19 tHolistic Development
// Guide.md, section 3): every example of the guide shows code as the repository has it, or is a sketch of a phase to come.
// - An excerpt is the line "<!-- excerpt: <path>#<selector> -->", then, after at most one blank line, a fenced code
//   block; path is relative to the repository, with '/'.
//   - A .cs file and a C# name, "Name" or "Type.Name" (a type, a nested type, a method, a property, a field, an event,
//     an enum member; a constructor is "Type.Type"): the fence is the declaration as Roslyn's node.ToString() gives it,
//     its attributes included, its leading comments and trivia not, compared line by line after the common indentation
//     and the trailing whitespace are removed. A name of several declarations (overloads) is a problem.
//   - A .json file and a JSON path, "$.a.b" with "[n]" for an array item (and "['a.b']" for a name with a dot): the
//     fence is the JSON of that value, compared as JSON (comments and trailing commas are allowed on both sides).
//   - No selector: the fence is the whole file, compared as text (trailing whitespace and final blank lines ignored).
// - A sketch is the line "<!-- sketch: Phase N -->", then a fence, for the code of a phase still to come (PhasesToCome,
//   or the set a caller passes); a sketch of a phase that is done (DonePhases) is a problem.
// - Every fence of C# or JSON (MarkedLanguages) is an excerpt or a sketch; a fence of another language (shell commands,
//   YAML, Markdown, Mermaid) needs no marker. A marker inside a fence is the fence's text, not a marker.
// Lines end with LF for the comparison (a source with CRLF matches). Reads with Roslyn's syntax, no compilation.
public static partial class GuideExcerpts
{
    // The guide, relative to the repository.
    public const string GuideFolder = "docs/Libraries/Testing/UI.Automation/guide";

    // The phases of the roadmap (docs/Libraries/Testing/UI.Automation/tholistic-plan.md) that are done: their code exists,
    // so the guide shows it by excerpts. A phase that is done moves here from PhasesToCome, and its sketches become
    // excerpts.
    public static readonly IReadOnlySet<int> DonePhases = new HashSet<int> { 1, 2, 3, 4, 5, 6 };

    // The phases whose code the guide may sketch: none, since the journeys (6) are done. A later phase of the roadmap
    // comes here while it is planned. The self tests pass a set of their own to Check and CheckChapter.
    public static readonly IReadOnlySet<int> PhasesToCome = new HashSet<int>();

    // The languages of the fences that must be an excerpt or a sketch.
    public static readonly IReadOnlySet<string> MarkedLanguages = new HashSet<string>(StringComparer.Ordinal) { "csharp", "cs", "json", "jsonc" };

    // The longest text of a line or a JSON value a problem shows.
    private const int ShownLength = 120;

    private const string MarkerForms = "<!-- excerpt: <path>#<selector> --> or <!-- sketch: Phase N -->";

    private const string NoFence = "the marker has no fence: a fenced code block follows a marker, after at most one blank line";

    private static readonly JsonDocumentOptions JsonOptions = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    // The guide of the repository that holds the test assembly (42.mono.slnx in a folder above its directory), or null
    // outside a repository, where the guide and the sources are not at hand and the check skips.
    public static GuideExcerptReport? CheckRepository(IFileSystem fileSystem)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        return Narration.NarrationTests.FindRepository(fileSystem) is { } repository ? Check(fileSystem, repository) : null;
    }

    // Every markdown file below the folder (relative to the repository), in the order of their paths; phasesToCome are the
    // phases a sketch may show, PhasesToCome by default.
    public static GuideExcerptReport Check(IFileSystem fileSystem, string repository, string folder = GuideFolder, IReadOnlySet<int>? phasesToCome = null)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentException.ThrowIfNullOrWhiteSpace(repository);
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);

        var root = fileSystem.Path.Combine(repository, folder);
        if (!fileSystem.Directory.Exists(root))
        {
            return new GuideExcerptReport(0, 0, [new GuideProblem(folder, 0, "the guide's folder does not exist")], []);
        }

        var chapters = fileSystem.Directory.EnumerateFiles(root, "*.md", SearchOption.AllDirectories)
            .Select(file => (File: file, Chapter: fileSystem.Path.GetRelativePath(repository, file).Replace('\\', '/')))
            .OrderBy(chapter => chapter.Chapter, StringComparer.Ordinal)
            .ToList();
        if (chapters.Count == 0)
        {
            return new GuideExcerptReport(0, 0, [new GuideProblem(folder, 0, "the guide's folder has no chapter (no .md file)")], []);
        }

        return GuideExcerptReport.Combine(chapters.Select(chapter => CheckChapter(fileSystem, repository, chapter.Chapter, fileSystem.File.ReadAllText(chapter.File), phasesToCome)));
    }

    // One chapter: chapter names it in the problems, and the excerpts' paths are relative to the repository; phasesToCome
    // are the phases a sketch may show, PhasesToCome by default.
    public static GuideExcerptReport CheckChapter(IFileSystem fileSystem, string repository, string chapter, string markdown, IReadOnlySet<int>? phasesToCome = null)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentException.ThrowIfNullOrWhiteSpace(repository);
        ArgumentException.ThrowIfNullOrWhiteSpace(chapter);
        ArgumentNullException.ThrowIfNull(markdown);

        var toCome = phasesToCome ?? PhasesToCome;
        var lines = SplitLines(markdown);
        var problems = new List<GuideProblem>();
        var sketches = new List<GuideSketch>();
        var excerpts = 0;
        Marker? pending = null;
        var blankAfterMarker = false;

        for (var index = 0; index < lines.Count; index++)
        {
            var line = lines[index];
            if (OpeningOf(line) is { } opening)
            {
                var fence = ReadFence(lines, index, opening);
                if (!fence.Closed)
                {
                    problems.Add(new GuideProblem(chapter, fence.Line, $"the fence is not closed: a line of {opening.Length} or more {opening.Character} closes it"));
                }

                if (pending is ExcerptMarker excerpt)
                {
                    excerpts++;
                    if (fence.Closed && CheckExcerpt(fileSystem, repository, excerpt, fence) is { } problem)
                    {
                        problems.Add(new GuideProblem(chapter, excerpt.Line, problem));
                    }
                }
                else if (pending is null && MarkedLanguages.Contains(fence.Language))
                {
                    problems.Add(new GuideProblem(chapter, fence.Line, $"a {fence.Language} fence without a marker: put <!-- excerpt: <path>#<selector> --> before it, or <!-- sketch: Phase N --> for the code of a phase to come"));
                }

                pending = null;
                index = fence.End;
                continue;
            }

            if (pending is not null)
            {
                if (string.IsNullOrWhiteSpace(line) && !blankAfterMarker)
                {
                    blankAfterMarker = true;
                    continue;
                }

                if (pending is not BrokenMarker)
                {
                    problems.Add(new GuideProblem(chapter, pending.Line, NoFence));
                }

                pending = null;
            }

            pending = MarkerOf(line, index + 1);
            blankAfterMarker = false;
            switch (pending)
            {
                case BrokenMarker broken:
                    problems.Add(new GuideProblem(chapter, broken.Line, $"the marker does not read as {MarkerForms}"));
                    break;

                case SketchMarker sketch:
                    sketches.Add(new GuideSketch(chapter, sketch.Line, sketch.Phase));
                    if (DonePhases.Contains(sketch.Phase))
                    {
                        problems.Add(new GuideProblem(chapter, sketch.Line, $"a sketch of Phase {sketch.Phase}, which is done: show its code by an excerpt (<!-- excerpt: <path>#<selector> -->)"));
                    }
                    else if (!toCome.Contains(sketch.Phase))
                    {
                        var phases = toCome.Count == 0 ? "and no phase is to come" : $"Phase {string.Join(", ", toCome.Order())}";
                        problems.Add(new GuideProblem(chapter, sketch.Line, $"a sketch of Phase {sketch.Phase}: a sketch shows only the code of a phase to come, {phases}"));
                    }

                    break;
            }
        }

        if (pending is not null and not BrokenMarker)
        {
            problems.Add(new GuideProblem(chapter, pending.Line, NoFence));
        }

        return new GuideExcerptReport(1, excerpts, problems, sketches);
    }

    // The problem of an excerpt, or null when its fence shows its source.
    private static string? CheckExcerpt(IFileSystem fileSystem, string repository, ExcerptMarker excerpt, Fence fence)
    {
        var hash = excerpt.Target.IndexOf('#', StringComparison.Ordinal);
        var path = hash < 0 ? excerpt.Target : excerpt.Target[..hash];
        var selector = hash < 0 ? null : excerpt.Target[(hash + 1)..];

        if (path.Length == 0 || path.Contains('\\', StringComparison.Ordinal) || path.StartsWith('/') || fileSystem.Path.IsPathRooted(path) || path.Split('/').Contains(".."))
        {
            return $"the excerpt's path {path} is not a path in the repository, relative to its root and with '/'";
        }

        var file = fileSystem.Path.Combine(repository, path);
        if (!fileSystem.File.Exists(file))
        {
            return $"the excerpt's file {path} does not exist";
        }

        var source = fileSystem.File.ReadAllText(file).TrimStart('﻿');
        if (selector is null)
        {
            return CompareText(path, source, fence);
        }

        if (selector.Length == 0)
        {
            return $"the excerpt of {path} has '#' without a selector: name a member or a JSON path after it, or leave '#' out for the whole file";
        }

        var extension = fileSystem.Path.GetExtension(path);
        if (string.Equals(extension, ".cs", StringComparison.OrdinalIgnoreCase))
        {
            return CompareCSharp(path, selector, source, fence);
        }

        if (string.Equals(extension, ".json", StringComparison.OrdinalIgnoreCase) || string.Equals(extension, ".jsonc", StringComparison.OrdinalIgnoreCase))
        {
            return CompareJson(path, selector, source, fence);
        }

        return $"{path} is neither a .cs nor a .json file, so its excerpt has no selector: excerpt the whole file (without '#')";
    }

    // The whole file, as text.
    private static string? CompareText(string path, string source, Fence fence)
    {
        var expected = Normalize(SplitLines(source).Select((text, index) => new NumberedLine(index + 1, text)), dedent: false);
        var shown = Normalize(fence.Lines, dedent: false);
        return FirstDifference(shown, expected, fence) is { } difference ? $"the fence differs from {path}: {difference}" : null;
    }

    // A declaration of the C# source, by its name.
    private static string? CompareCSharp(string path, string selector, string source, Fence fence)
    {
        var segments = selector.Split('.').Select(segment => segment.TrimStart('@')).ToArray();
        if (segments.Any(segment => !SyntaxFacts.IsValidIdentifier(segment)))
        {
            return $"{selector} is not a C# name of {path}: 'Name' or 'Type.Name' (a constructor is 'Type.Type')";
        }

        var root = CSharpSyntaxTree.ParseText(source).GetCompilationUnitRoot();
        var matches = Declarations(root)
            .Where(declaration => declaration.Matches(segments))
            .Select(declaration => declaration.Node)
            .Distinct()
            .ToList();

        switch (matches.Count)
        {
            case 0:
                return $"{path} declares no {selector}";

            case > 1:
                return $"{selector} names {matches.Count} declarations of {path} (lines {string.Join(", ", matches.Select(LineOf))}), such as overloads: excerpt another member, whose name is its own";
        }

        var node = matches[0];
        var text = node.SyntaxTree.GetText();
        var start = text.Lines.GetLineFromPosition(node.Span.Start);

        // The text before the declaration on its first line, as its indentation: node.ToString() starts at its first token.
        var prefix = new string(text.ToString(TextSpan.FromBounds(start.Start, node.Span.Start)).Select(character => char.IsWhiteSpace(character) ? character : ' ').ToArray());
        var expected = Normalize(SplitLines(prefix + node.ToString()).Select((line, index) => new NumberedLine(start.LineNumber + 1 + index, line)), dedent: true);
        var shown = Normalize(fence.Lines, dedent: true);
        return FirstDifference(shown, expected, fence) is { } difference ? $"the fence differs from {path}#{selector}: {difference}" : null;
    }

    // A value of the JSON source, by its path.
    private static string? CompareJson(string path, string selector, string source, Fence fence)
    {
        if (ParseJsonPath(selector) is not { } segments)
        {
            return $"{selector} is not a JSON path of {path}: '$.a.b', with '[n]' for an array item";
        }

        JsonNode? document;
        try
        {
            document = JsonNode.Parse(source, documentOptions: JsonOptions);
        }
        catch (JsonException exception)
        {
            return $"{path} is not JSON: {exception.Message}";
        }

        JsonNode? shown;
        try
        {
            shown = JsonNode.Parse(string.Join('\n', fence.Lines.Select(line => line.Text)), documentOptions: JsonOptions);
        }
        catch (JsonException exception)
        {
            return $"the fence is not JSON: {exception.Message}";
        }

        try
        {
            var current = document;
            var at = "$";
            foreach (var segment in segments)
            {
                if (segment.Name is { } name)
                {
                    if (current is not JsonObject item)
                    {
                        return $"{path} has no {selector}: {at} is {KindOf(current)}, not an object";
                    }

                    if (!item.TryGetPropertyValue(name, out current))
                    {
                        return $"{path} has no {selector}: {at} has no property {name}";
                    }
                }
                else
                {
                    if (current is not JsonArray array)
                    {
                        return $"{path} has no {selector}: {at} is {KindOf(current)}, not an array";
                    }

                    if (segment.Index >= array.Count)
                    {
                        return $"{path} has no {selector}: {at} has {Items(array.Count)}";
                    }

                    current = array[segment.Index];
                }

                at += segment;
            }

            return FirstJsonDifference(shown, current, selector) is { } difference
                ? $"the fence differs from {path}#{selector} at {difference.At}: the fence has {difference.Shown}, the source has {difference.Expected}"
                : null;
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            // A property twice in an object.
            return $"the fence or {path} cannot be read as JSON: {exception.Message}";
        }
    }

    // The first difference of the fence's lines from the source's, or null when they are equal.
    private static string? FirstDifference(IReadOnlyList<NumberedLine> shown, IReadOnlyList<NumberedLine> expected, Fence fence)
    {
        for (var index = 0; index < Math.Max(shown.Count, expected.Count); index++)
        {
            if (index >= shown.Count)
            {
                return $"the fence ends at line {fence.ClosingLine}, where line {expected[index].Number} of the source goes on with {Quote(expected[index].Text)}";
            }

            if (index >= expected.Count)
            {
                return expected.Count == 0
                    ? $"line {shown[index].Number} has {Quote(shown[index].Text)}, but the source is empty"
                    : $"line {shown[index].Number} has {Quote(shown[index].Text)} after the end of the source at line {expected[^1].Number}";
            }

            if (!string.Equals(shown[index].Text, expected[index].Text, StringComparison.Ordinal))
            {
                return $"line {shown[index].Number} has {Quote(shown[index].Text)} where line {expected[index].Number} of the source has {Quote(expected[index].Text)}";
            }
        }

        return null;
    }

    // The first difference of the fence's JSON from the source's value, at its path from the selector.
    private static JsonDifference? FirstJsonDifference(JsonNode? shown, JsonNode? expected, string at)
    {
        if (shown is null || expected is null)
        {
            return shown is null && expected is null ? null : new JsonDifference(at, Show(shown), Show(expected));
        }

        if (shown.GetValueKind() != expected.GetValueKind())
        {
            return new JsonDifference(at, Show(shown), Show(expected));
        }

        switch (expected)
        {
            case JsonObject expectedObject:
                var shownObject = shown.AsObject();
                foreach (var (name, value) in expectedObject)
                {
                    var child = at + new JsonSegment(name, 0);
                    if (!shownObject.TryGetPropertyValue(name, out var shownValue))
                    {
                        return new JsonDifference(child, "nothing", Show(value));
                    }

                    if (FirstJsonDifference(shownValue, value, child) is { } difference)
                    {
                        return difference;
                    }
                }

                foreach (var (name, value) in shownObject)
                {
                    if (!expectedObject.ContainsKey(name))
                    {
                        return new JsonDifference(at + new JsonSegment(name, 0), Show(value), "nothing");
                    }
                }

                return null;

            case JsonArray expectedArray:
                var shownArray = shown.AsArray();
                for (var index = 0; index < Math.Min(shownArray.Count, expectedArray.Count); index++)
                {
                    if (FirstJsonDifference(shownArray[index], expectedArray[index], at + new JsonSegment(null, index)) is { } difference)
                    {
                        return difference;
                    }
                }

                return shownArray.Count == expectedArray.Count ? null : new JsonDifference(at, Items(shownArray.Count), Items(expectedArray.Count));

            default:
                return JsonNode.DeepEquals(shown, expected) ? null : new JsonDifference(at, Show(shown), Show(expected));
        }
    }

    // "$" and its segments: ".name", "[n]", "['name']" or "[\"name\"]"; null when the path does not parse.
    private static IReadOnlyList<JsonSegment>? ParseJsonPath(string selector)
    {
        if (!selector.StartsWith('$'))
        {
            return null;
        }

        var segments = new List<JsonSegment>();
        var position = 1;
        while (position < selector.Length)
        {
            switch (selector[position])
            {
                case '.':
                    var end = position + 1;
                    while (end < selector.Length && selector[end] is not '.' and not '[')
                    {
                        end++;
                    }

                    if (end == position + 1)
                    {
                        return null;
                    }

                    segments.Add(new JsonSegment(selector[(position + 1)..end], 0));
                    position = end;
                    break;

                case '[':
                    var close = selector.IndexOf(']', position);
                    if (close < 0)
                    {
                        return null;
                    }

                    var inner = selector[(position + 1)..close];
                    if (int.TryParse(inner, NumberStyles.None, CultureInfo.InvariantCulture, out var index))
                    {
                        segments.Add(new JsonSegment(null, index));
                    }
                    else if (inner.Length >= 2 && inner[0] is '\'' or '"' && inner[^1] == inner[0])
                    {
                        segments.Add(new JsonSegment(inner[1..^1], 0));
                    }
                    else
                    {
                        return null;
                    }

                    position = close + 1;
                    break;

                default:
                    return null;
            }
        }

        return segments;
    }

    // The declarations a selector may name, with the names of their containing types and their own.
    private static IEnumerable<Declaration> Declarations(CompilationUnitSyntax root)
    {
        foreach (var node in root.DescendantNodes())
        {
            string[] names = node switch
            {
                BaseTypeDeclarationSyntax type => [type.Identifier.ValueText],
                DelegateDeclarationSyntax @delegate => [@delegate.Identifier.ValueText],
                MethodDeclarationSyntax method => [method.Identifier.ValueText],
                PropertyDeclarationSyntax property => [property.Identifier.ValueText],
                EventDeclarationSyntax @event => [@event.Identifier.ValueText],
                BaseFieldDeclarationSyntax field => field.Declaration.Variables.Select(variable => variable.Identifier.ValueText).Distinct(StringComparer.Ordinal).ToArray(),
                ConstructorDeclarationSyntax constructor => [constructor.Identifier.ValueText],
                EnumMemberDeclarationSyntax member => [member.Identifier.ValueText],
                _ => [],
            };

            if (names.Length == 0)
            {
                continue;
            }

            var types = node.Ancestors().OfType<BaseTypeDeclarationSyntax>().Select(type => type.Identifier.ValueText).Reverse().ToList();
            foreach (var name in names)
            {
                yield return new Declaration(node, [.. types, name], node is ConstructorDeclarationSyntax);
            }
        }
    }

    // The marker of the line, or null when the line is none: an excerpt, a sketch, or a line that starts as a marker and
    // reads as neither (a BrokenMarker).
    private static Marker? MarkerOf(string line, int number)
    {
        if (!MarkerStart().IsMatch(line))
        {
            return null;
        }

        if (ExcerptLine().Match(line) is { Success: true } excerpt)
        {
            return new ExcerptMarker(number, excerpt.Groups["target"].Value);
        }

        if (SketchLine().Match(line) is { Success: true } sketch && int.TryParse(sketch.Groups["phase"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var phase))
        {
            return new SketchMarker(number, phase);
        }

        return new BrokenMarker(number);
    }

    // The opening of a fence, three or more backticks or tildes and the info string, whose first word is the language;
    // the info string of a backtick fence has no backtick (CommonMark). Any indentation, so a fence in a list counts.
    private static FenceOpening? OpeningOf(string line)
    {
        var match = FenceStart().Match(line);
        if (!match.Success)
        {
            return null;
        }

        var fence = match.Groups["fence"].Value;
        var info = match.Groups["info"].Value.Trim();
        if (fence[0] == '`' && info.Contains('`', StringComparison.Ordinal))
        {
            return null;
        }

        var language = info.Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? string.Empty;
        return new FenceOpening(match.Groups["indent"].Value.Length, fence[0], fence.Length, language.ToLowerInvariant());
    }

    // The fence that opens at the index, up to the line that closes it (the same character, at least as many, nothing
    // else), or to the end of the chapter; its lines without the indentation of its opening.
    private static Fence ReadFence(IReadOnlyList<string> lines, int index, FenceOpening opening)
    {
        var content = new List<NumberedLine>();
        for (var next = index + 1; next < lines.Count; next++)
        {
            var closing = FenceEnd().Match(lines[next]);
            if (closing.Success && closing.Groups["fence"].Value[0] == opening.Character && closing.Groups["fence"].Value.Length >= opening.Length)
            {
                return new Fence(index + 1, opening.Language, content, true, next);
            }

            content.Add(new NumberedLine(next + 1, Unindent(lines[next], opening.Indent)));
        }

        return new Fence(index + 1, opening.Language, content, false, lines.Count - 1);
    }

    // Up to count leading whitespace characters removed.
    private static string Unindent(string line, int count)
    {
        var removed = 0;
        while (removed < count && removed < line.Length && char.IsWhiteSpace(line[removed]))
        {
            removed++;
        }

        return line[removed..];
    }

    // The lines without their trailing whitespace and the blank lines at the end; with dedent also without the blank
    // lines at the start and without the indentation common to the lines that are not blank.
    private static IReadOnlyList<NumberedLine> Normalize(IEnumerable<NumberedLine> lines, bool dedent)
    {
        var trimmed = lines.Select(line => line with { Text = line.Text.TrimEnd() }).ToList();
        while (trimmed.Count > 0 && trimmed[^1].Text.Length == 0)
        {
            trimmed.RemoveAt(trimmed.Count - 1);
        }

        if (!dedent)
        {
            return trimmed;
        }

        while (trimmed.Count > 0 && trimmed[0].Text.Length == 0)
        {
            trimmed.RemoveAt(0);
        }

        var indentation = trimmed.Where(line => line.Text.Length > 0).Select(line => line.Text.TakeWhile(char.IsWhiteSpace).Count()).DefaultIfEmpty(0).Min();
        return trimmed.Select(line => line.Text.Length == 0 ? line : line with { Text = line.Text[indentation..] }).ToList();
    }

    private static List<string> SplitLines(string text)
    {
        return text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n').ToList();
    }

    private static int LineOf(SyntaxNode node)
    {
        return node.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
    }

    private static string Quote(string text)
    {
        return $"\"{Shorten(text)}\"";
    }

    private static string Show(JsonNode? node)
    {
        return Shorten(node?.ToJsonString() ?? "null");
    }

    private static string Shorten(string text)
    {
        return text.Length > ShownLength ? $"{text[..ShownLength]}…" : text;
    }

    private static string Items(int count)
    {
        return count == 1 ? "1 item" : $"{count} items";
    }

    private static string KindOf(JsonNode? node)
    {
        return node?.GetValueKind() switch
        {
            null or JsonValueKind.Null => "null",
            JsonValueKind.Object => "an object",
            JsonValueKind.Array => "an array",
            JsonValueKind.String => "a string",
            JsonValueKind.Number => "a number",
            _ => "a boolean",
        };
    }

    // A line that starts as a marker: "<!--" and the word excerpt or sketch.
    [GeneratedRegex(@"^\s*<!--\s*(?:excerpt|sketch)\b", RegexOptions.IgnoreCase)]
    private static partial Regex MarkerStart();

    [GeneratedRegex(@"^\s*<!--\s*excerpt:\s*(?<target>\S(?:.*\S)?)\s*-->\s*$")]
    private static partial Regex ExcerptLine();

    [GeneratedRegex(@"^\s*<!--\s*sketch:\s*Phase\s+(?<phase>\d+)\s*-->\s*$")]
    private static partial Regex SketchLine();

    [GeneratedRegex(@"^(?<indent>[ \t]*)(?<fence>`{3,}|~{3,})(?<info>.*)$")]
    private static partial Regex FenceStart();

    [GeneratedRegex(@"^[ \t]*(?<fence>`{3,}|~{3,})[ \t]*$")]
    private static partial Regex FenceEnd();

    // A line of a fence or a source with its number (from 1) in its file.
    private sealed record NumberedLine(int Number, string Text);

    // The opening line of a fence: its indentation, its character ('`' or '~') and how many, and its language.
    private sealed record FenceOpening(int Indent, char Character, int Length, string Language);

    // A fence: the number of its opening line, its language, its lines, whether a line closed it, and the index of its
    // last line (the closing line, or the chapter's last).
    private sealed record Fence(int Line, string Language, IReadOnlyList<NumberedLine> Lines, bool Closed, int End)
    {
        public int ClosingLine => End + 1;
    }

    private abstract record Marker(int Line);

    private sealed record ExcerptMarker(int Line, string Target) : Marker(Line);

    private sealed record SketchMarker(int Line, int Phase) : Marker(Line);

    // A line that starts as a marker and reads as none; its problem is reported once, and the fence after it with it.
    private sealed record BrokenMarker(int Line) : Marker(Line);

    // A declaration of a source and its name with those of its containing types, outermost first.
    private sealed record Declaration(SyntaxNode Node, IReadOnlyList<string> Names, bool IsConstructor)
    {
        // The segments name the end of Names; a constructor needs its type too ("Type.Type"), so "Type" is the type.
        public bool Matches(IReadOnlyList<string> segments)
        {
            if ((IsConstructor && segments.Count < 2) || segments.Count > Names.Count)
            {
                return false;
            }

            return Names.Skip(Names.Count - segments.Count).SequenceEqual(segments, StringComparer.Ordinal);
        }
    }

    // A segment of a JSON path: a property (Name) or an array item (Index).
    private sealed record JsonSegment(string? Name, int Index)
    {
        public override string ToString()
        {
            if (Name is null)
            {
                return $"[{Index.ToString(CultureInfo.InvariantCulture)}]";
            }

            return Name.Length > 0 && !Name.Contains('.', StringComparison.Ordinal) && !Name.Contains('[', StringComparison.Ordinal) ? $".{Name}" : $"['{Name}']";
        }
    }

    private sealed record JsonDifference(string At, string Shown, string Expected);
}
