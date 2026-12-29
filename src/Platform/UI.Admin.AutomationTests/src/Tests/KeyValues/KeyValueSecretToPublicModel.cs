namespace _42.Platform.UI.Admin.AutomationTests.Tests.KeyValues;

// The model of KeyValueSecretTests.KeyValues_SetNewSecretValue_SavesAndMakesPublic in KeyValueSecretTests.json: the key
// of a secret, its value and protection level, its second value on the same level, and the level and the value of the
// version that makes it public.
public sealed record KeyValueSecretToPublicModel(
    string Key,
    string Value,
    string Level,
    string NewValue,
    string NewLevel,
    string PublicValue)
{
    public string NewValue { get; } = ModelValue.Require(NewValue, NewValue != Value, "must differ from value");

    public string PublicValue { get; } = ModelValue.Require(
        PublicValue,
        PublicValue != Value && PublicValue != NewValue,
        "must differ from value and newValue");
}
