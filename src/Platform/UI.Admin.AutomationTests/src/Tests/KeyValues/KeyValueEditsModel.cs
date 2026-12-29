namespace _42.Platform.UI.Admin.AutomationTests.Tests.KeyValues;

// The model of KeyValueDetailTests.KeyValues_EditPublicValue_SavesNewVersions in KeyValueDetailTests.json: the key and
// the values of its three versions, the first one created, the second saved with Save and the third with Ctrl/Cmd+S.
public sealed record KeyValueEditsModel(string Key, string First, string Second, string Third)
{
    public string Second { get; } = ModelValue.Require(Second, Second != First, "must differ from first");

    public string Third { get; } = ModelValue.Require(Third, Third != Second, "must differ from second");
}
