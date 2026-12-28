namespace _42.Platform.UI.Admin.AutomationTests.Tests.KeyValues;

// The model of KeyValueDetailTests.KeyValues_EditPublicValue_SavesNewVersions in KeyValueDetailTests.json: the key and
// the values of its three versions, the first one created, the second saved with Save and the third with Ctrl/Cmd+S.
public sealed record KeyValueEditsModel(string Key, string First, string Second, string Third);
