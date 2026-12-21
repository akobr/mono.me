using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.RegularExpressions;

namespace _42.Testing.UI.Automation;

// The name of a recording set and of its files: case-<id>-<yyyyMMdd>-<the first 7 characters of the commit>, for a test
// that is a variant of JSON models also -<$name>, then the suffix of the file (RecordingSetFiles), e.g.
// case-491-20261219-3a6b6db.webm, case-491-20261219-3a6b6db-type.webm, or the timeline of the case SCH-TYP-06,
// case-SCH-TYP-06-20261219-3a6b6db.timeline.json. Every publisher, store and player names sets so. A case id is
// letters, digits, '.', '_' and '-', and starts and ends with a letter or a digit; the short commit is letters, digits
// and '_'; the '-' of a variant's name is written '_'. So a name is read from its end, and an id may contain '-': the
// part before the last one is the day (8 digits) and the last one the commit, or it is the commit (at most 7
// characters) and the last one the variant.
public sealed partial record RecordingSetName(string CaseId, DateOnly Date, string Commit, string Suffix, string? Variant = null)
{
    public const string Prefix = "case-";

    private const int ShortCommitLength = 7;

    // The name without the suffix: case-<id>-<yyyyMMdd>-<commit>, and -<variant> for a variant of a test.
    public string BaseName => string.Create(CultureInfo.InvariantCulture, $"{Prefix}{CaseId}-{Date:yyyyMMdd}-{Commit}{VariantPart}");

    public string FileName => BaseName + Suffix;

    private string VariantPart => Variant is null ? string.Empty : $"-{Variant.Replace('-', '_')}";

    // The base name of the set of a case recorded at recordedAt (its day in its own offset) of the commit, and of the
    // variant of the test (TestIdentity.Variant). Throws ArgumentException for an id, a commit or a variant that a name
    // cannot hold.
    public static string Create(string caseId, DateTimeOffset recordedAt, string commit, string? variant = null)
    {
        ArgumentNullException.ThrowIfNull(caseId);
        ArgumentNullException.ThrowIfNull(commit);

        var id = caseId.Trim();
        if (!IsCaseId(id))
        {
            throw new ArgumentException($"'{caseId}' cannot name a recording set: a case id is letters, digits, '.', '_' and '-', and starts and ends with a letter or a digit.", nameof(caseId));
        }

        var shortCommit = ShortCommit(commit);
        if (!CommitPattern().IsMatch(shortCommit))
        {
            throw new ArgumentException($"'{commit}' cannot name a recording set: its first {ShortCommitLength} characters must be letters, digits or '_'.", nameof(commit));
        }

        if (variant is not null && !VariantPattern().IsMatch(variant))
        {
            throw new ArgumentException($"'{variant}' cannot name a recording set: the name of a variant is letters and digits in words joined by '-'.", nameof(variant));
        }

        return new RecordingSetName(id, DateOnly.FromDateTime(recordedAt.DateTime), shortCommit, string.Empty, variant).BaseName;
    }

    // The first 7 characters of the trimmed commit.
    public static string ShortCommit(string commit)
    {
        ArgumentNullException.ThrowIfNull(commit);

        var trimmed = commit.Trim();
        return trimmed.Length > ShortCommitLength ? trimmed[..ShortCommitLength] : trimmed;
    }

    // The start of the names of a case's sets, case-<id>-; the sets of an id with more parts (12-A of 12) share it, so
    // compare the CaseId of a parsed name.
    public static string CasePrefix(string caseId)
    {
        ArgumentNullException.ThrowIfNull(caseId);
        return $"{Prefix}{caseId.Trim()}-";
    }

    // Whether a set's name can hold the id.
    public static bool IsCaseId([NotNullWhen(true)] string? caseId)
    {
        return caseId is not null && CaseIdPattern().IsMatch(caseId);
    }

    // The parts of the name of a set's file, or of its base name (with an empty Suffix): read from the end, the suffix,
    // the variant (with '-' again) if there is one, the commit, the date (a real day), and the id before them. False for
    // a name that is not one of a set.
    public static bool TryParse(string? fileName, [NotNullWhen(true)] out RecordingSetName? name)
    {
        name = null;
        if (string.IsNullOrEmpty(fileName))
        {
            return false;
        }

        var match = NamePattern().Match(fileName);
        if (!match.Success
            || !DateOnly.TryParseExact(match.Groups["date"].ValueSpan, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            return false;
        }

        name = new RecordingSetName(
            match.Groups["id"].Value,
            date,
            match.Groups["commit"].Value,
            match.Groups["suffix"].Value,
            match.Groups["variant"] is { Success: true } variant ? variant.Value.Replace('_', '-') : null);
        return true;
    }

    [GeneratedRegex(@"^[A-Za-z0-9](?:[A-Za-z0-9._-]*[A-Za-z0-9])?\z", RegexOptions.CultureInvariant)]
    private static partial Regex CaseIdPattern();

    [GeneratedRegex(@"^[A-Za-z0-9_]+\z", RegexOptions.CultureInvariant)]
    private static partial Regex CommitPattern();

    [GeneratedRegex(@"^[A-Za-z0-9]+(?:-[A-Za-z0-9]+)*\z", RegexOptions.CultureInvariant)]
    private static partial Regex VariantPattern();

    // The id is greedy and the rest is anchored at the end, so the last -<date>-<commit> before the variant or the suffix
    // ends the id.
    [GeneratedRegex(@"^case-(?<id>[A-Za-z0-9](?:[A-Za-z0-9._-]*[A-Za-z0-9])?)-(?<date>[0-9]{8})-(?<commit>[A-Za-z0-9_]{1,7})(?:-(?<variant>[A-Za-z0-9_]+))?(?<suffix>(?:\.[A-Za-z0-9]+)*)\z", RegexOptions.CultureInvariant)]
    private static partial Regex NamePattern();
}
