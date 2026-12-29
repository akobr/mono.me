using System.Text.RegularExpressions;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.KeyValues;

// The model of KeyValueCreateTests.KeyValues_NewKeyInvalidInput_ShowsFieldErrors in KeyValueCreateTests.json: a valid
// key, which the test never creates; three keys against the grammar, by what is wrong with each; and the lengths of a
// key and of a value just over their limits of 128 characters and 24,576 bytes.
// The page has one message for every fault of a key, so each of the three keys must have its own fault and no other.
public sealed partial record KeyValueInvalidInputModel(
    string Key,
    string LeadingDigit,
    string Hyphen,
    string EmptySegment,
    int TooLongKeyLength,
    int TooLongValueLength)
{
    public string LeadingDigit { get; } = ModelValue.Require(
        LeadingDigit,
        LeadingDigit.Length > 0 && char.IsAsciiDigit(LeadingDigit[0]) && Grammar().IsMatch($"k{LeadingDigit}"),
        "must start with a digit and have no other fault");

    public string Hyphen { get; } = ModelValue.Require(
        Hyphen,
        Hyphen.Contains('-', StringComparison.Ordinal) && Grammar().IsMatch(Hyphen.Replace('-', '_')),
        "must have a hyphen and no other fault");

    public string EmptySegment { get; } = ModelValue.Require(
        EmptySegment,
        EmptySegment.Contains("..", StringComparison.Ordinal) && Grammar().IsMatch(EmptySegment.Replace("..", ".", StringComparison.Ordinal)),
        "must have two dots in a row and no other fault");

    public int TooLongKeyLength { get; } = ModelValue.Require(TooLongKeyLength, TooLongKeyLength == 129, "must be 129, one over the limit of 128");

    public int TooLongValueLength { get; } = ModelValue.Require(
        TooLongValueLength,
        TooLongValueLength == 24_577,
        "must be 24577, one over the limit of 24576");

    // The grammar of a key: segments of letters, digits and '_' that start with no digit, with a dot between them.
    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_]*(?:\.[A-Za-z_][A-Za-z0-9_]*)*\z")]
    private static partial Regex Grammar();
}
