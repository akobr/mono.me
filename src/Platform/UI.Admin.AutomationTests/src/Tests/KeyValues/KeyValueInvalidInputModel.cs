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
    int TooLongValueLength);
