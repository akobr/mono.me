using _42.Platform.UI.Admin.Automation.Pages;
using _42.Platform.UI.Admin.AutomationTests.Tests.KeyValues;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Settings;

// The model of SettingsPreferencesTests.Preferences_PersonalDateFormat_WinsOverProject in SettingsPreferencesTests.json: the
// key value whose "Updated" shows the dates, and the date formats of the project and of the person by their patterns, two
// formats other than yyyy-mm-dd.
public sealed record PersonalDateFormatModel(KeyValueEntry Pair, string ProjectFormat, string PersonalFormat)
{
    public string ProjectFormat { get; } = ModelValue.Require(
        ProjectFormat,
        ProjectFormat != DateFormatSelect.IsoFormat,
        "must not be yyyy-mm-dd, the format of a new project");

    public string PersonalFormat { get; } = ModelValue.Require(PersonalFormat, PersonalFormat != ProjectFormat, "must differ from projectFormat");
}
