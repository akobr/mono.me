namespace _42.Platform.UI.Admin.AutomationTests.Tests.KeyValues;

// The model of KeyValueSecretTests.KeyValues_ChangeProtectionToHsm_KeepsValue in KeyValueSecretTests.json: the key of a
// secret, its value, its protection level, and the level it moves to with the same value, which the project has to
// allow first (both by their labels).
public sealed record KeyValueLevelMoveModel(string Key, string Value, string Level, string NewLevel)
{
    public string NewLevel { get; } = ModelValue.Require(NewLevel, NewLevel == "HSM", "must be HSM, the level that the case moves to; the test is skipped on a target without the level");
}
