namespace _42.Platform.UI.Admin.AutomationTests.Tests.Settings;

// The model of SettingsPreferencesTests.Preferences_PersonalTypeName_WinsOverProject in SettingsPreferencesTests.json: the
// annotation type by its code, the name and the color that the project gives it, and the personal name that wins over the
// project's. The color is one of TypeColors.Picked.
public sealed record PersonalTypeNameModel(string TypeCode, string ProjectName, string ProjectColor, string PersonalName);
