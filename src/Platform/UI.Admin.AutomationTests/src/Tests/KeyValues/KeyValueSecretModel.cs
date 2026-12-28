namespace _42.Platform.UI.Admin.AutomationTests.Tests.KeyValues;

// The model of the tests that need one secret: KeyValueSecretTests.KeyValues_StandardSecret_RevealsCopiesAndHides and
// KeyValues_RevealedSecret_MasksAfterSixtySeconds. The key, its secret value and its protection level (the level's
// label).
public sealed record KeyValueSecretModel(string Key, string Value, string Level);
