using _42.Platform.UI.Admin.Automation.Pages;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Settings;

// The model of SettingsSharedTests.Settings_ResetTypes_RestoresBuiltInNames in SettingsSharedTests.json: the type that gets
// a name and a plural, and the type that gets a color (its label, one of TypeColors.Picked) and a generated name of
// NameLength characters, more than the 40 that the field keeps. The types are given by their codes. The
// test expects the plural of the name, "Batches", and the label of the renamed type, "Reset Subject".
public sealed record TypeResetModel(string RenamedType, string Name, string Plural, string RecoloredType, string Color, int NameLength)
{
    public int NameLength { get; } = ModelValue.Require(
        NameLength,
        NameLength > TypeAppearanceEditor.MaxNameLength,
        "must be more than the 40 characters that the field keeps");
}
