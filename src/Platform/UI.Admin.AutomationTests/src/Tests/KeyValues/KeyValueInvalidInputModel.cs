namespace _42.Platform.UI.Admin.AutomationTests.Tests.KeyValues;

// The model of KeyValueCreateTests.KeyValues_NewKeyInvalidInput_ShowsFieldErrors in KeyValueCreateTests.json: a valid
// key, which the test never creates; three keys against the grammar, by what is wrong with each; and the lengths of a
// key and of a value just over their limits of 128 characters and 24,576 bytes.
public sealed record KeyValueInvalidInputModel(
    string Key,
    string LeadingDigit,
    string Hyphen,
    string EmptySegment,
    int TooLongKeyLength,
    int TooLongValueLength)
{
    public string LeadingDigit { get; } = ModelValue.Require(
        LeadingDigit,
        LeadingDigit.Length > 0 && char.IsAsciiDigit(LeadingDigit[0]),
        "must start with a digit, or the test creates the key");

    public string Hyphen { get; } = ModelValue.Require(
        Hyphen,
        char.IsAsciiLetter(Hyphen[0]) && Hyphen.Contains('-', StringComparison.Ordinal),
        "must start with a letter and have a hyphen, or the hyphen is not what the page refuses");

    public string EmptySegment { get; } = ModelValue.Require(
        EmptySegment,
        EmptySegment.Contains("..", StringComparison.Ordinal),
        "must have two dots in a row, or the test creates the key");

    public int TooLongKeyLength { get; } = ModelValue.Require(TooLongKeyLength, TooLongKeyLength == 129, "must be 129, one over the limit of 128");

    public int TooLongValueLength { get; } = ModelValue.Require(
        TooLongValueLength,
        TooLongValueLength == 24_577,
        "must be 24577, one over the limit of 24576");
}
