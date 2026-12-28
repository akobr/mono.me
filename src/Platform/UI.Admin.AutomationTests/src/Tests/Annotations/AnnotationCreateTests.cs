using System.Text.RegularExpressions;
using _42.Platform.UI.Admin.Automation.Data;
using _42.Platform.UI.Admin.Automation.Pages;
using _42.Testing.UI.Automation;
using _42.Testing.UI.Automation.Runtime.TUnit;
using static Microsoft.Playwright.Assertions;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Annotations;

// New Annotation: the dialog "New annotation", its key preview, its checks and its time zone, and a create over a
// deleted key.
[Area(Area.Annotations)]
public sealed class AnnotationCreateTests : PlatformTest
{
    // The model of NewAnnotation_Execution_CreatesMissingAncestors (JsonModels).
    public static IEnumerable<TestDataRow<NewAnnotationModel>> Executions()
        => JsonModels.Read<NewAnnotationModel>(typeof(AnnotationCreateTests), nameof(NewAnnotation_Execution_CreatesMissingAncestors));

    // The model of NewAnnotation_InvalidOrExistingKey_DisablesCreate (JsonModels).
    public static IEnumerable<TestDataRow<AnnotationNameChecksModel>> NameChecks()
        => JsonModels.Read<AnnotationNameChecksModel>(typeof(AnnotationCreateTests), nameof(NewAnnotation_InvalidOrExistingKey_DisablesCreate));

    // The model of NewAnnotation_DeletedKey_RestoresOrRecreates (JsonModels).
    public static IEnumerable<TestDataRow<RestoredSubjectsModel>> DeletedSubjects()
        => JsonModels.Read<RestoredSubjectsModel>(typeof(AnnotationCreateTests), nameof(NewAnnotation_DeletedKey_RestoresOrRecreates));

    // ANN-NEW-01: New annotation creates an execution with its missing ancestors.
    // The dialog starts at Execution in the project's default time zone, UTC: no test saves the project settings of the
    // target project (the default time zone of SET-BRW-01 is a disposable project's). Three new names,
    // each through 'Create "<name>"', make the key, and the preview lists the four ancestors the API creates with it;
    // Create opens the new execution's detail with its title, as active and in UTC, and the subject's filter counts
    // the execution and its subject's three keys. The execution, its title and the filter come from the JSON model
    // (AnnotationCreateTests.json).
    [Test]
    [MethodDataSource(nameof(Executions))]
    [TestCase(69)]
    [UserRole(Role.Editor)]
    public async Task NewAnnotation_Execution_CreatesMissingAncestors(NewAnnotationModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("s", PlatformData.AnnotationPart());
        Placeholders.Set("r", PlatformData.AnnotationPart());
        Placeholders.Set("c", PlatformData.AnnotationPart());
        Placeholders.Set("t", PlatformData.Title());
        var model = Fill(declared);
        var execution = model.Key;
        var parts = execution.Split('.');
        var title = model.Title;
        var annotations = new AnnotationsPage(App, Routes);
        await Step(1, "Open the Annotations page and click \"New\"");
        await annotations.OpenAsync();

        var dialog = await annotations.OpenNewAnnotationAsync();
        await Expect(dialog.TypeSelect).ToHaveTextAsync("Execution");
        await Expect(dialog.FillInTheNames).ToBeVisibleAsync();
        await Expect(dialog.TimeZone.Button).ToHaveTextAsync("UTC");

        await Step(2, "Type a new subject, responsibility and context");
        await dialog.FillPartAsync("Subject", parts[1]);
        await dialog.FillPartAsync("Responsibility", parts[2]);
        await dialog.FillPartAsync("Context", parts[3]);
        await Expect(dialog.KeyPreview).ToHaveTextAsync(execution);
        var ancestors = string.Join(
            ", ",
            PlatformData.AncestorKey(execution, PlatformData.Usage),
            PlatformData.AncestorKey(execution, PlatformData.Context),
            PlatformData.AncestorKey(execution, PlatformData.Responsibility),
            PlatformData.AncestorKey(execution, PlatformData.Subject));
        await Expect(dialog.MissingAncestors).ToHaveTextAsync($"The API also creates the missing ancestors: {ancestors}");

        await Step(3, "Fill \"Title\" and click \"Create\"");
        await dialog.TitleField.FillAsync(title);
        await dialog.CreateButton.ClickAsync();
        await Expect(App.Toast($"{execution} created")).ToBeVisibleAsync();
        await Expect(dialog.Root).ToBeHiddenAsync();

        await Step(4, "Look at the new execution's page");
        var detail = new AnnotationDetail(App, Routes);
        await App.ExpectAtAsync(Routes.Annotation(execution));
        await Expect(detail.Identity).ToHaveTextAsync(execution);
        await Expect(detail.Title).ToHaveValueAsync(title);
        await Expect(detail.StatusBadge).ToHaveTextAsync("Active");
        await Expect(detail.TimeZoneButton).ToHaveTextAsync("UTC");

        await Step(5, "Close the page and filter by the subject");
        await detail.CloseAsync();
        await annotations.WaitForCatalogAsync();
        await annotations.FilterAsync(model.Filter);
        await Because("the filter shows the 4 annotations of the subject");
        await Expect(annotations.FilterCount).ToHaveTextAsync(AnnotationsPage.FilterCountOf(4));
    }

    // ANN-NEW-02: New annotation rejects dotted names and existing keys.
    // A name with a dot is refused with its message and makes no key; the name of an existing subject makes its key,
    // which the dialog marks as existing; both keep Create disabled. A context of the existing subject, picked from the
    // suggestions, needs no missing ancestor and can be created, and Cancel leaves it uncreated. The names and the filter
    // come from the JSON model (AnnotationCreateTests.json).
    [Test]
    [MethodDataSource(nameof(NameChecks))]
    [TestCase(71)]
    [UserRole(Role.Editor)]
    public async Task NewAnnotation_InvalidOrExistingKey_DisablesCreate(AnnotationNameChecksModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("s", PlatformData.AnnotationPart());
        Placeholders.Set("c", PlatformData.AnnotationPart());
        Placeholders.Set("a", PlatformData.AnnotationPart());
        Placeholders.Set("b", PlatformData.AnnotationPart());
        var model = Fill(declared);
        var subjectKey = model.Existing;
        var subject = subjectKey.Split('.')[1];
        var contextKey = model.Context;
        var context = contextKey.Split('.')[2];
        var annotations = new AnnotationsPage(App, Routes);
        await annotations.OpenAsync();
        await annotations.BulkCreateAsync(subjectKey);
        await annotations.WaitForCatalogAsync();

        await Step(1, "Open \"New\", choose \"Subject\" and type a name with a dot");
        var dialog = await annotations.OpenNewAnnotationAsync();
        await dialog.SelectTypeAsync("Subject");
        await dialog.NameField.FillAsync(model.DottedName);
        await Expect(dialog.PartError("Names cannot contain dots.")).ToBeVisibleAsync();
        await Expect(dialog.FillInTheNames).ToBeVisibleAsync();
        await Expect(dialog.CreateButton).ToBeDisabledAsync();

        await Step(2, "Change \"Name\" to an existing subject");
        await dialog.NameField.FillAsync(subject);
        await Expect(dialog.KeyPreview).ToHaveTextAsync(subjectKey);
        await Expect(dialog.AlreadyExists).ToBeVisibleAsync();
        await Expect(dialog.CreateButton).ToBeDisabledAsync();

        await Step(3, "Choose \"Context\", pick the subject and type a name");
        await dialog.SelectTypeAsync("Context");
        await dialog.PickExistingPartAsync("Subject", subject);
        await dialog.NameField.FillAsync(context);
        await Expect(dialog.KeyPreview).ToHaveTextAsync(contextKey);
        await Expect(dialog.MissingAncestors).ToBeHiddenAsync();
        await Expect(dialog.CreateButton).ToBeEnabledAsync();

        await Step(4, "Click \"Cancel\"");
        await dialog.CancelAsync();

        await Step(5, "Filter for the contexts of the subject");
        await annotations.FilterAsync(model.Filter);
        await Expect(annotations.NoMatchingAnnotations).ToBeVisibleAsync();
    }

    // ANN-NEW-04: New annotation over a deleted key: Cancel, Restore and update, Create new.
    // Create of a deleted key asks "Deleted annotations" (its title, who deleted it) after a lookup that writes nothing:
    // Cancel keeps the dialog and sends no write. "Restore and update" brings the key back with its saved title and
    // its history (deleted, restored); "Create new" over another deleted key starts it empty, as a new lifetime of the
    // key in its history. The two keys and the title come from the JSON model (AnnotationCreateTests.json).
    [Test]
    [MethodDataSource(nameof(DeletedSubjects))]
    [TestCase(73)]
    [UserRole(Role.Editor)]
    public async Task NewAnnotation_DeletedKey_RestoresOrRecreates(RestoredSubjectsModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("s1", PlatformData.AnnotationPart());
        Placeholders.Set("s2", PlatformData.AnnotationPart());
        Placeholders.Set("t", PlatformData.Title());
        var model = Fill(declared);
        var restored = model.Restored;
        var recreated = model.Recreated;
        var title = model.Title;
        await InstallRequestRecorderAsync();
        var annotations = new AnnotationsPage(App, Routes);
        await annotations.OpenAsync();
        var user = await App.SignedInNameAsync();
        await annotations.BulkCreateAsync(restored, recreated);

        var detail = new AnnotationDetail(App, Routes);
        var history = new AnnotationHistory(App);
        await detail.OpenAsync(restored);
        await Expect(detail.Identity).ToHaveTextAsync(restored);
        await detail.Title.FillAsync(title);
        await detail.SaveFormAsync();
        await detail.DeleteAsync(restored);
        await detail.OpenAsync(recreated);
        await Expect(detail.Identity).ToHaveTextAsync(recreated);
        await detail.DeleteAsync(recreated);

        await Step(1, "Open \"New\", enter a deleted subject and click \"Create\"");
        await ClearRecordedRequestsAsync();
        var dialog = await annotations.OpenNewAnnotationAsync();
        await dialog.SelectTypeAsync("Subject");
        await dialog.FillPartAsync("Name", restored.Split('.')[1]);
        var deleted = await dialog.CreateOverDeletedAsync();
        var item = deleted.Item(restored);
        await Expect(item).ToContainTextAsync(title);
        await Because("the subject is listed as deleted by the signed-in user");
        await Expect(item).ToContainTextAsync(new Regex($@"Deleted .+ by\s+{Regex.Escape(user)}"));
        await Expect(deleted.CancelButton).ToBeVisibleAsync();
        await Expect(deleted.CreateNewButton).ToBeVisibleAsync();
        await Expect(deleted.Button(DeletedKeysDialog.RestoreAndUpdateLabel)).ToBeVisibleAsync();

        await Step(2, "Click \"Cancel\"");
        await deleted.CancelAsync();
        await Expect(dialog.Root).ToBeVisibleAsync();
        await Expect(dialog.KeyPreview).ToHaveTextAsync(restored);
        await ExpectRequestAsync(IsDeletedKeyLookup, "the lookup of deleted keys (POST …/annotations/deleted/lookup)");
        await ExpectNoRequestAsync(request => IsWriteOf(restored)(request) || IsDeletedKeyRestore(request), $"a write of {restored} or a restore (…/annotations/deleted/restore) after Cancel");

        await Step(3, "Click \"Create\", then \"Restore and update\"");
        deleted = await dialog.CreateOverDeletedAsync();
        await deleted.RestoreAsync(DeletedKeysDialog.RestoreAndUpdateLabel);
        await Expect(App.Toast($"{restored} restored and updated")).ToBeVisibleAsync();
        await Expect(dialog.Root).ToBeHiddenAsync();
        await App.ExpectAtAsync(Routes.Annotation(restored));
        await Expect(detail.Title).ToHaveValueAsync(title);

        await Step(4, "Click \"History\"");
        await detail.OpenHistoryTabAsync(restored);
        await history.WaitForEntryAsync(Routes.AnnotationHistory(restored), "Restored");
        await Expect(detail.History).ToContainTextAsync("Deleted");
        await Expect(detail.History).ToContainTextAsync("Restored");

        await Step(5, "Leave the page and re-create the other deleted subject");
        await detail.CloseAsync();
        dialog = await annotations.OpenNewAnnotationAsync();
        await dialog.SelectTypeAsync("Subject");
        await dialog.FillPartAsync("Name", recreated.Split('.')[1]);
        deleted = await dialog.CreateOverDeletedAsync();
        await deleted.CreateNewAsync();
        await Expect(App.Toast($"{recreated} created")).ToBeVisibleAsync();
        await Expect(dialog.Root).ToBeHiddenAsync();
        await App.ExpectAtAsync(Routes.Annotation(recreated));
        await Expect(detail.Identity).ToHaveTextAsync(recreated);
        await Expect(detail.Title).ToHaveValueAsync(string.Empty);

        await Step(6, "Click \"History\"");
        await detail.OpenHistoryTabAsync(recreated);
        await history.WaitForEntryAsync(Routes.AnnotationHistory(recreated), "Re-created");
        await Because("\"Re-created\" follows the separator \"New lifetime\"");
        await Expect(detail.History).ToContainTextAsync(new Regex(@"New lifetime\s*Re-created"));
    }
}
