namespace _42.Platform.UI.Admin.AutomationTests.Tests.Settings;

// The model of SettingsProjectTests.Settings_SaveDescription_ShowsOnOrganizationOverview in SettingsProjectTests.json: the
// lengths of two generated descriptions, one that the form refuses (over 500 characters) and one that it saves (at most
// 500).
public sealed record DescriptionLengthsModel(int Refused, int Saved)
{
    public int Refused { get; } = ModelValue.Require(Refused, Refused == Saved + 1, "must be one more than saved, the limit");
}
