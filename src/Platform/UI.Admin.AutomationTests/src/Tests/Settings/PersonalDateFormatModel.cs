using _42.Platform.UI.Admin.AutomationTests.Tests.KeyValues;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Settings;

// The model of SettingsPreferencesTests.Preferences_PersonalDateFormat_WinsOverProject in SettingsPreferencesTests.json: the
// key value whose "Updated" shows the dates, and the date formats of the project and of the person by their patterns, two
// formats other than yyyy-mm-dd.
public sealed record PersonalDateFormatModel(KeyValueEntry Pair, string ProjectFormat, string PersonalFormat);
