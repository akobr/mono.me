using _42.Platform.UI.Admin.Automation.Pages;
using _42.Platform.UI.Admin.AutomationTests.Tests.KeyValues;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Settings;

// The model of SettingsSharedTests.Settings_DateFormat_ChangesShownDates in SettingsSharedTests.json: the key value whose
// "Updated" shows the dates, and the date format that the test gives the project, by its pattern, not yyyy-mm-dd.
public sealed record DateFormatModel(KeyValueEntry Pair, string ProjectFormat)
{
    public string ProjectFormat { get; } = ModelValue.Require(
        ProjectFormat,
        ProjectFormat != DateFormatSelect.IsoFormat,
        "must not be yyyy-mm-dd, the format of a new project");
}
