using System.Buffers.Text;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;

namespace _42.Platform.Storyteller.ChangeEvents;

// Where a watch of a view's change events goes on: the view and the sequence of the last event the watch considered
// (also one its filter left out). The client holds it as an opaque string, base64url of
// "v1|{organization}|{project}|{view}|{sequence}"; the names are percent-escaped, so a name can never break the fields.
public sealed record class ChangeEventResumeToken(string Organization, string Project, string View, long Sequence)
{
    public const string CurrentVersion = "v1";

    // Far above any token of real names, so a value that cannot be one is refused before it is decoded.
    public const int MaxLength = 1_024;

    private const char Separator = '|';

    public static ChangeEventResumeToken Create(string organization, string project, string view, long sequence)
    {
        ArgumentException.ThrowIfNullOrEmpty(organization);
        ArgumentException.ThrowIfNullOrEmpty(project);
        ArgumentException.ThrowIfNullOrEmpty(view);
        ArgumentOutOfRangeException.ThrowIfNegative(sequence);
        return new ChangeEventResumeToken(organization, project, view, sequence);
    }

    // False for anything that is not a token of this version: not base64url, not five fields, an empty name, or a
    // sequence that is not a non-negative number.
    public static bool TryParse(string? value, [NotNullWhen(true)] out ChangeEventResumeToken? token)
    {
        token = null;

        if (string.IsNullOrEmpty(value) || value.Length > MaxLength || !Base64Url.IsValid(value))
        {
            return false;
        }

        string text;

        try
        {
            text = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(Base64Url.DecodeFromChars(value));
        }
        catch (Exception exception) when (exception is FormatException or DecoderFallbackException)
        {
            return false;
        }

        var fields = text.Split(Separator);

        if (fields.Length != 5
            || !string.Equals(fields[0], CurrentVersion, StringComparison.Ordinal)
            || !TryUnescape(fields[1], out var organization)
            || !TryUnescape(fields[2], out var project)
            || !TryUnescape(fields[3], out var view)
            || !long.TryParse(fields[4], NumberStyles.None, CultureInfo.InvariantCulture, out var sequence))
        {
            return false;
        }

        token = new ChangeEventResumeToken(organization, project, view, sequence);
        return true;
    }

    // The token names exactly this view: a token of another view (or another organization) never continues here.
    public bool IsOf(string organization, string project, string view)
    {
        return string.Equals(Organization, organization, StringComparison.Ordinal)
               && string.Equals(Project, project, StringComparison.Ordinal)
               && string.Equals(View, view, StringComparison.Ordinal);
    }

    public ChangeEventResumeToken At(long sequence)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(sequence);
        return this with { Sequence = sequence };
    }

    public string Format()
    {
        var text = string.Join(
            Separator,
            CurrentVersion,
            Uri.EscapeDataString(Organization),
            Uri.EscapeDataString(Project),
            Uri.EscapeDataString(View),
            Sequence.ToString(CultureInfo.InvariantCulture));
        return Base64Url.EncodeToString(Encoding.UTF8.GetBytes(text));
    }

    private static bool TryUnescape(string field, [NotNullWhen(true)] out string? value)
    {
        value = field.Length == 0 ? null : Uri.UnescapeDataString(field);
        return !string.IsNullOrEmpty(value);
    }
}
