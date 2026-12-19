using System.IO.Abstractions;
using System.Text;
using System.Text.RegularExpressions;

namespace _42.Platform.UI.Admin.AutomationTests.Checks;

// The check of the guide's links (docs/Libraries/Testing/UI.Automation/specs/2026-12-19 tHolistic Development Guide.md,
// "Done when": the guide's links resolve): every relative link of a chapter names a file or a folder of the repository,
// and its #anchor a heading of the markdown page it links, by GitHub's slugs (the heading's text in lowercase, without
// punctuation, '-' for each space, and -1, -2 … for a heading that repeats), or an <a id="…"> or <a name="…"> of it.
// - A link is [text](target), an image ![text](target) or a reference definition [label]: target; a target with a
//   scheme (https:, mailto:) is not checked, an empty path is the chapter itself, and the path is URL-decoded.
// - A fence and an inline code span are text: their links are not links.
// Reads the files only; no network.
public static partial class GuideLinks
{
    private const string AnchorHint = " (a heading's anchor is its text in lowercase, without punctuation, with '-' for each space)";

    // The links of the guide of the repository that holds the test assembly (42.mono.slnx in a folder above its
    // directory), or null outside a repository, where the guide is not at hand and the check skips.
    public static GuideLinkReport? CheckRepository(IFileSystem fileSystem)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        return Narration.NarrationTests.FindRepository(fileSystem) is { } repository ? Check(fileSystem, repository) : null;
    }

    // Every markdown file below the folder (relative to the repository), in the order of their paths.
    public static GuideLinkReport Check(IFileSystem fileSystem, string repository, string folder = GuideExcerpts.GuideFolder)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentException.ThrowIfNullOrWhiteSpace(repository);
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);

        var root = fileSystem.Path.Combine(repository, folder);
        if (!fileSystem.Directory.Exists(root))
        {
            return new GuideLinkReport(0, 0, [new GuideProblem(folder, 0, "the guide's folder does not exist")]);
        }

        var anchors = new Dictionary<string, IReadOnlySet<string>>(StringComparer.OrdinalIgnoreCase);
        var chapters = fileSystem.Directory.EnumerateFiles(root, "*.md", SearchOption.AllDirectories)
            .Select(file => (File: file, Chapter: fileSystem.Path.GetRelativePath(repository, file).Replace('\\', '/')))
            .OrderBy(chapter => chapter.Chapter, StringComparer.Ordinal)
            .ToList();

        return GuideLinkReport.Combine(chapters.Select(chapter => CheckChapter(fileSystem, repository, chapter.Chapter, fileSystem.File.ReadAllText(chapter.File), anchors)));
    }

    // One chapter: chapter is its path from the repository, with '/', which its relative links start from.
    public static GuideLinkReport CheckChapter(IFileSystem fileSystem, string repository, string chapter, string markdown)
    {
        return CheckChapter(fileSystem, repository, chapter, markdown, new Dictionary<string, IReadOnlySet<string>>(StringComparer.OrdinalIgnoreCase));
    }

    // The anchors of a markdown page: GitHub's slug of each heading outside the fences, and every <a id> and <a name>.
    public static IReadOnlySet<string> AnchorsOf(string markdown)
    {
        ArgumentNullException.ThrowIfNull(markdown);

        var anchors = new HashSet<string>(StringComparer.Ordinal);
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (line, _) in ProseLines(markdown))
        {
            var heading = Heading().Match(line);
            if (heading.Success)
            {
                var slug = Slug(HeadingText(heading.Groups["text"].Value));
                var count = counts.GetValueOrDefault(slug);
                counts[slug] = count + 1;
                anchors.Add(count == 0 ? slug : $"{slug}-{count}");
            }

            foreach (Match html in HtmlAnchor().Matches(line))
            {
                anchors.Add(html.Groups["anchor"].Value);
            }
        }

        return anchors;
    }

    // GitHub's slug of a heading's text (github-slugger): lowercase, without what is not a letter, a mark, a digit, a
    // connector such as '_', a space or a hyphen, and '-' for each space.
    public static string Slug(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return NotInSlug().Replace(text.ToLowerInvariant(), string.Empty).Replace(' ', '-');
    }

    private static GuideLinkReport CheckChapter(IFileSystem fileSystem, string repository, string chapter, string markdown, Dictionary<string, IReadOnlySet<string>> anchors)
    {
        ArgumentNullException.ThrowIfNull(fileSystem);
        ArgumentException.ThrowIfNullOrWhiteSpace(repository);
        ArgumentException.ThrowIfNullOrWhiteSpace(chapter);
        ArgumentNullException.ThrowIfNull(markdown);

        var root = fileSystem.Path.GetFullPath(repository);
        var chapterFile = fileSystem.Path.GetFullPath(fileSystem.Path.Combine(root, chapter));
        var problems = new List<GuideProblem>();
        var links = 0;

        foreach (var (line, number) in ProseLines(markdown))
        {
            var prose = WithoutCode(line);
            var targets = InlineLink().Matches(prose).Select(match => match.Groups["target"].Value)
                .Concat(ReferenceDefinition().Matches(prose).Select(match => match.Groups["target"].Value));
            foreach (var link in targets)
            {
                if (Scheme().IsMatch(link))
                {
                    continue;
                }

                links++;
                if (Resolve(fileSystem, root, chapterFile, link, markdown, anchors) is { } problem)
                {
                    problems.Add(new GuideProblem(chapter, number, $"{link}: {problem}"));
                }
            }
        }

        return new GuideLinkReport(1, links, problems);
    }

    // The problem of a relative link, or null when it resolves.
    private static string? Resolve(IFileSystem fileSystem, string root, string chapterFile, string link, string markdown, Dictionary<string, IReadOnlySet<string>> anchors)
    {
        var hash = link.IndexOf('#', StringComparison.Ordinal);
        var path = Uri.UnescapeDataString(hash < 0 ? link : link[..hash]);
        var anchor = hash < 0 ? null : Uri.UnescapeDataString(link[(hash + 1)..]);

        // An anchor of the chapter itself: its own headings, from the text that was read.
        if (path.Length == 0)
        {
            return string.IsNullOrEmpty(anchor) || AnchorsOf(markdown).Contains(anchor)
                ? null
                : $"the chapter has no heading #{anchor}{AnchorHint}";
        }

        var target = fileSystem.Path.GetFullPath(fileSystem.Path.Combine(fileSystem.Path.GetDirectoryName(chapterFile)!, path));
        var relative = fileSystem.Path.GetRelativePath(root, target).Replace('\\', '/');
        if (relative == ".." || relative.StartsWith("../", StringComparison.Ordinal) || fileSystem.Path.IsPathRooted(relative))
        {
            return $"{path} is outside the repository";
        }

        if (!fileSystem.File.Exists(target) && !fileSystem.Directory.Exists(target))
        {
            return $"{relative} does not exist";
        }

        if (string.IsNullOrEmpty(anchor))
        {
            return null;
        }

        if (!string.Equals(fileSystem.Path.GetExtension(target), ".md", StringComparison.OrdinalIgnoreCase) || !fileSystem.File.Exists(target))
        {
            return $"an anchor into {relative}, which is not a markdown page";
        }

        if (!anchors.TryGetValue(target, out var known))
        {
            known = AnchorsOf(fileSystem.File.ReadAllText(target));
            anchors[target] = known;
        }

        return known.Contains(anchor) ? null : $"{relative} has no heading #{anchor}{AnchorHint}";
    }

    // The lines outside the fences, with their numbers (from 1). A fence opens with three or more backticks or tildes and
    // closes with a line of at least as many of the same character and nothing else.
    private static IEnumerable<(string Line, int Number)> ProseLines(string markdown)
    {
        var lines = markdown.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        string? fence = null;
        for (var index = 0; index < lines.Length; index++)
        {
            var line = lines[index];
            var match = FenceStart().Match(line);
            if (fence is not null)
            {
                if (match.Success && match.Groups["fence"].Value[0] == fence[0] && match.Groups["fence"].Value.Length >= fence.Length && line.Trim().Trim(fence[0]).Length == 0)
                {
                    fence = null;
                }

                continue;
            }

            if (match.Success)
            {
                fence = match.Groups["fence"].Value;
                continue;
            }

            yield return (line, index + 1);
        }
    }

    // The line with its inline code spans blanked: a run of backticks opens a span that the next run of as many closes.
    private static string WithoutCode(string line)
    {
        var text = new StringBuilder(line);
        var position = 0;
        while (position < line.Length)
        {
            if (line[position] != '`')
            {
                position++;
                continue;
            }

            var length = 0;
            while (position + length < line.Length && line[position + length] == '`')
            {
                length++;
            }

            var close = FindClosing(line, position + length, length);
            if (close < 0)
            {
                position += length;
                continue;
            }

            for (var blank = position; blank < close + length; blank++)
            {
                text[blank] = ' ';
            }

            position = close + length;
        }

        return text.ToString();
    }

    // The start of the next run of exactly length backticks from start, or -1.
    private static int FindClosing(string line, int start, int length)
    {
        var position = start;
        while (position < line.Length)
        {
            if (line[position] != '`')
            {
                position++;
                continue;
            }

            var run = 0;
            while (position + run < line.Length && line[position + run] == '`')
            {
                run++;
            }

            if (run == length)
            {
                return position;
            }

            position += run;
        }

        return -1;
    }

    // The text a heading renders: no HTML tags, a link's text only, no code ticks, no emphasis.
    private static string HeadingText(string raw)
    {
        var text = HtmlTag().Replace(raw, string.Empty);
        text = LinkText().Replace(text, "${text}");
        text = CodeTicks().Replace(text, "${code}");
        text = StrongEmphasis().Replace(text, "${text}");
        text = Emphasis().Replace(text, "${text}");
        return text.Trim();
    }

    [GeneratedRegex(@"^\s{0,3}#{1,6}\s+(?<text>.*?)\s*#*\s*$")]
    private static partial Regex Heading();

    [GeneratedRegex(@"<a\s+(?:name|id)=""(?<anchor>[^""]+)""")]
    private static partial Regex HtmlAnchor();

    [GeneratedRegex(@"[^\p{L}\p{M}\p{N}\p{Pc} -]")]
    private static partial Regex NotInSlug();

    [GeneratedRegex(@"\]\(\s*<?(?<target>[^)\s>]+)>?(?:\s+""[^""]*"")?\s*\)")]
    private static partial Regex InlineLink();

    [GeneratedRegex(@"^\s*\[[^\]]+\]:\s*<?(?<target>\S+?)>?(?:\s|$)")]
    private static partial Regex ReferenceDefinition();

    [GeneratedRegex(@"^[a-zA-Z][a-zA-Z0-9+.-]*:")]
    private static partial Regex Scheme();

    [GeneratedRegex(@"^\s*(?<fence>`{3,}|~{3,})")]
    private static partial Regex FenceStart();

    [GeneratedRegex(@"<[^>]+>")]
    private static partial Regex HtmlTag();

    [GeneratedRegex(@"!?\[(?<text>[^\]]*)\]\([^)]*\)")]
    private static partial Regex LinkText();

    [GeneratedRegex(@"`(?<code>[^`]*)`")]
    private static partial Regex CodeTicks();

    [GeneratedRegex(@"(\*\*|__)(?<text>.*?)\1")]
    private static partial Regex StrongEmphasis();

    [GeneratedRegex(@"(\*|_)(?<text>\S.*?\S|\S)\1")]
    private static partial Regex Emphasis();
}
