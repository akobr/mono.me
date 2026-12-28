namespace _42.Platform.UI.Admin.AutomationTests.Tests.Settings;

// The model of SettingsSharedTests.Settings_CustomizeType_ShowsOnTemplates in SettingsSharedTests.json: the annotation type
// by its code, and the name, the color and the icon that the project gives it, the last two by their labels in the editor.
// TypeColors knows the colors of the type and of the label. The test expects the plural of the name, "Jobs".
public sealed record TypeAppearanceModel(string TypeCode, string Name, string Color, string Icon);
