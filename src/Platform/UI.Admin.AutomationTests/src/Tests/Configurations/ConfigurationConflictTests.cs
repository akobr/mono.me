using System.Text.Json.Nodes;
using _42.Platform.UI.Admin.Automation.Data;
using _42.Platform.UI.Admin.Automation.Pages;
using _42.Platform.UI.Admin.Automation.Steps;
using _42.Testing.UI.Automation;
using _42.Testing.UI.Automation.Runtime.TUnit;
using static Microsoft.Playwright.Assertions;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Configurations;

// Save Conflicts: a save sends a JSON Patch whose test operations guard every value it replaces or removes, so another
// writer's change of such a value since the editor loaded opens "Someone else changed this configuration" (Overwrite,
// Reload, discard mine, Copy mine), while a change of another value merges. The other writer is the mock's hook on
// the mock, a second page of the same sign-in on a deployed target.
[Area(Area.Configurations)]
public sealed class ConfigurationConflictTests : PlatformTest
{
    // The model of Configurations_ConcurrentChange_OverwriteSavesMine (JsonModels).
    public static IEnumerable<TestDataRow<ConfigurationConflictModel>> Overwrites()
        => JsonModels.Read<ConfigurationConflictModel>(typeof(ConfigurationConflictTests), nameof(Configurations_ConcurrentChange_OverwriteSavesMine));

    // The model of Configurations_ConcurrentChange_ReloadTakesTheirs (JsonModels).
    public static IEnumerable<TestDataRow<ConfigurationConflictModel>> Reloads()
        => JsonModels.Read<ConfigurationConflictModel>(typeof(ConfigurationConflictTests), nameof(Configurations_ConcurrentChange_ReloadTakesTheirs));

    // The model of Configurations_ConcurrentChangeElsewhere_MergesWithoutConflict (JsonModels).
    public static IEnumerable<TestDataRow<ConfigurationConflictModel>> Merges()
        => JsonModels.Read<ConfigurationConflictModel>(typeof(ConfigurationConflictTests), nameof(Configurations_ConcurrentChangeElsewhere_MergesWithoutConflict));

    // CFG-CON-01: A concurrent change of the same value opens the conflict dialog, and Overwrite saves mine.
    // While this editor holds count 2 unsaved, another writer stores count 7 (v3); the save's test of count 1 fails,
    // the dialog compares theirs with yours (labelled side by side from 1024 px), and Overwrite stores mine as v4. The
    // documents of both writers come from the JSON model (ConfigurationConflictTests.json).
    [Test]
    [MethodDataSource(nameof(Overwrites))]
    [TestCase(125)]
    [UserRole(Role.Editor)]
    public async Task Configurations_ConcurrentChange_OverwriteSavesMine(ConfigurationConflictModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("key", PlatformData.AnnotationKey(PlatformData.Responsibility));
        var model = Fill(declared);
        await ConfigurationSteps.BulkCreateAsync(App, Routes, model.Annotation);

        var configuration = new ConfigurationDetail(App, Routes);
        await configuration.OpenAsync(model.Annotation);
        await ConfigurationSteps.StoreVersionsAsync(App, configuration, ConfigurationText.OneLine(model.Stored));

        await Step(1, "Replace the editor text without saving");
        await configuration.Document.ReplaceAsync(ConfigurationText.OneLine(model.Mine));
        await Expect(configuration.Changes(1)).ToBeVisibleAsync();

        await Step(2, "Let another writer save count 7");
        await ChangeAsAnotherWriterAsync(model.Annotation, model.Theirs, 3);
        await Expect(configuration.Editor).ToContainTextAsync(ConfigurationText.Member(model.Mine, "count"));
        await Expect(configuration.Changes(1)).ToBeVisibleAsync();

        await Step(3, "Press Ctrl/Cmd+S");
        await configuration.Document.PressSaveAsync();
        var conflict = configuration.ConflictDialog;
        await conflict.ExpectOpenAsync();
        await Expect(conflict.Description).ToBeVisibleAsync();
        await ExpectSideLabelsAsync(conflict);

        await Step(4, "Click \"Overwrite\"");
        await conflict.OverwriteAsync();
        await Expect(App.Toast("Configuration saved (v4)")).ToBeVisibleAsync();

        await Step(5, "Click the tab \"Effective\"");
        var effective = await configuration.OpenEffectiveAsync();
        await Expect(effective).ToContainTextAsync(ConfigurationText.Member(model.Mine, "count"));
        await Expect(effective).Not.ToContainTextAsync(ConfigurationText.Member(model.Theirs, "count"));
    }

    // CFG-CON-02: Reload, discard mine takes the stored version, and Copy mine copies mine.
    // In the conflict dialog Copy mine copies the edited document (2-space JSON) and reads "Copied"; Reload, discard
    // mine puts the other writer's document (v3) into the editor, with nothing left to save. The documents of both
    // writers come from the JSON model (ConfigurationConflictTests.json).
    [Test]
    [MethodDataSource(nameof(Reloads))]
    [TestCase(140)]
    [UserRole(Role.Editor)]
    public async Task Configurations_ConcurrentChange_ReloadTakesTheirs(ConfigurationConflictModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("key", PlatformData.AnnotationKey(PlatformData.Responsibility));
        var model = Fill(declared);
        await InstallClipboardRecorderAsync();
        await ConfigurationSteps.BulkCreateAsync(App, Routes, model.Annotation);

        var configuration = new ConfigurationDetail(App, Routes);
        await configuration.OpenAsync(model.Annotation);
        await ConfigurationSteps.StoreVersionsAsync(App, configuration, ConfigurationText.OneLine(model.Stored));

        await Step(1, "Replace the text, let another writer save count 7 and press Ctrl/Cmd+S");
        await configuration.Document.ReplaceAsync(ConfigurationText.OneLine(model.Mine));
        await ChangeAsAnotherWriterAsync(model.Annotation, model.Theirs, 3);
        await configuration.Document.PressSaveAsync();
        var conflict = configuration.ConflictDialog;
        await conflict.ExpectOpenAsync();

        await Step(2, "Click \"Copy mine\"");
        await conflict.CopyMineButton.ClickAsync();
        await Expect(conflict.CopiedButton).ToBeVisibleAsync();
        await WaitForCopiedTextAsync(ConfigurationText.Indented(model.Mine));

        await Step(3, "Click \"Reload, discard mine\"");
        await conflict.ReloadAsync();
        await Expect(configuration.Editor).ToContainTextAsync(ConfigurationText.Member(model.Theirs, "count"));
        await Expect(configuration.ChangeCounter).ToHaveCountAsync(0);
        await Expect(configuration.SaveButton).ToBeDisabledAsync();

        await Step(4, "Look at the version badge");
        await Expect(configuration.VersionBadge(3)).ToBeVisibleAsync();
    }

    // CFG-CON-03: A concurrent change of another value merges without a conflict.
    // Only replaced and removed values are guarded, so another writer's new key does not conflict with this editor's
    // replace of count: the save stores v4 without the dialog, and Effective has both changes. The documents of both
    // writers come from the JSON model (ConfigurationConflictTests.json).
    [Test]
    [MethodDataSource(nameof(Merges))]
    [TestCase(150)]
    [UserRole(Role.Editor)]
    public async Task Configurations_ConcurrentChangeElsewhere_MergesWithoutConflict(ConfigurationConflictModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("key", PlatformData.AnnotationKey(PlatformData.Responsibility));
        var model = Fill(declared);
        await ConfigurationSteps.BulkCreateAsync(App, Routes, model.Annotation);

        var configuration = new ConfigurationDetail(App, Routes);
        await configuration.OpenAsync(model.Annotation);
        await ConfigurationSteps.StoreVersionsAsync(App, configuration, ConfigurationText.OneLine(model.Stored));

        await Step(1, "Replace the editor text");
        await configuration.Document.ReplaceAsync(ConfigurationText.OneLine(model.Mine));
        await Expect(configuration.Changes(1)).ToBeVisibleAsync();

        await Step(2, "Let another writer add a note");
        await ChangeAsAnotherWriterAsync(model.Annotation, model.Theirs, 3);
        await Expect(configuration.Editor).ToContainTextAsync(ConfigurationText.Member(model.Mine, "count"));
        await Expect(configuration.Editor).Not.ToContainTextAsync("\"note\"");
        await Expect(configuration.Changes(1)).ToBeVisibleAsync();

        await Step(3, "Press Ctrl/Cmd+S");
        await configuration.SaveAsync(4);
        await Expect(configuration.ConflictDialog.Root).ToHaveCountAsync(0);

        await Step(4, "Click the tab \"Effective\"");
        var effective = await configuration.OpenEffectiveAsync();
        await Expect(effective).ToContainTextAsync(ConfigurationText.Member(model.Mine, "count"));
        await Expect(effective).ToContainTextAsync(ConfigurationText.Member(model.Theirs, "note"));
    }

    // The diff of theirs and yours is side by side with its labels from 1024 px, unified without them below.
    private async Task ExpectSideLabelsAsync(ConfigurationConflictDialog conflict)
    {
        if (Page.ViewportSize is not { Width: < VersionsView.SplitDiffWidth })
        {
            await Expect(conflict.TheirsLabel).ToBeVisibleAsync();
            await Expect(conflict.YoursLabel).ToBeVisibleAsync();
        }
        else
        {
            await Expect(conflict.TheirsLabel).ToHaveCountAsync(0);
            await Expect(conflict.YoursLabel).ToHaveCountAsync(0);
        }
    }

    // Another writer stores the changes over the configuration's top-level values as the next version (expected): on
    // the mock with its window.storytellerMock hook (as Grace Hopper; a second page has data of its own there), on a
    // deployed target in a second page of the same sign-in, which opens the configuration, merges the changes into its
    // JSON and saves. This page does not know of the change until it reads the configuration again.
    private async Task ChangeAsAnotherWriterAsync(string key, JsonObject changes, int expectedVersion)
    {
        if (Target.IsMock)
        {
            await MockApi.ChangeConfigurationAsync(key, changes);
            return;
        }

        var writer = await OpenSecondPageAsync();
        try
        {
            var configuration = new ConfigurationDetail(writer, Routes);
            await configuration.OpenAsync(key);
            await configuration.JsonMode.ClickAsync();
            await Expect(configuration.Editor).ToBeVisibleAsync();
            var document = JsonNode.Parse(await configuration.Document.TextAsync())!.AsObject();
            foreach (var (name, value) in changes)
            {
                // A copy: a node belongs to one document, and this one to the model.
                document[name] = value?.DeepClone();
            }

            await configuration.SetDocumentAsync(ConfigurationText.Indented(document));
            await configuration.SaveAsync(expectedVersion);
        }
        finally
        {
            await writer.Page.CloseAsync();
        }

        await Page.BringToFrontAsync();
    }
}
