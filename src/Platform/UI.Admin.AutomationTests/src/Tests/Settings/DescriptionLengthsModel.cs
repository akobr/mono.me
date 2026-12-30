namespace _42.Platform.UI.Admin.AutomationTests.Tests.Settings;

// The model of SettingsProjectTests.Settings_SaveDescription_ShowsOnOrganizationOverview in SettingsProjectTests.json: the
// lengths of two generated descriptions, one that the form refuses (over 500 characters) and one that it saves (at most
// 500).
public sealed record DescriptionLengthsModel(int Refused, int Saved)
{
    public int Refused { get; } = ModelValue.Require(Refused, Refused == 501, "must be 501, one over the limit of 500");

    public int Saved { get; } = ModelValue.Require(Saved, Saved == 500, "must be 500, the limit");
}
