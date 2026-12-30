using System.Text.RegularExpressions;
using _42.Platform.UI.Admin.Automation.Data;
using _42.Platform.UI.Admin.Automation.Pages;
using _42.Testing.UI.Automation;
using _42.Testing.UI.Automation.Runtime.TUnit;
using static Microsoft.Playwright.Assertions;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Annotations;

// Filtering: the filter language of the catalog, its chips, count and notices, and the phone's filter sheet.
[Area(Area.Annotations)]
public sealed partial class AnnotationFilterTests : PlatformTest
{
    // The term that each toggle of the phone's filter sheet writes into the filter.
    private static readonly IReadOnlyDictionary<string, string> ToggleTerms = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Executions"] = "type:exe",
        ["Active"] = "is:active",
        ["Has a configuration"] = "has:config",
    };

    // The model of AnnotationFilter_Qualifiers_NarrowTheCatalog (JsonModels).
    public static IEnumerable<TestDataRow<AnnotationQualifiersModel>> Qualifiers()
        => JsonModels.Read<AnnotationQualifiersModel>(typeof(AnnotationFilterTests), nameof(AnnotationFilter_Qualifiers_NarrowTheCatalog));

    // The model of AnnotationFilter_InvalidTerms_WarnAndAreIgnored (JsonModels).
    public static IEnumerable<TestDataRow<InvalidFilterTermsModel>> InvalidTerms()
        => JsonModels.Read<InvalidFilterTermsModel>(typeof(AnnotationFilterTests), nameof(AnnotationFilter_InvalidTerms_WarnAndAreIgnored));

    // The model of AnnotationFilter_PhoneSheet_BuildsTheQuery (JsonModels).
    public static IEnumerable<TestDataRow<FilterSheetModel>> SheetToggles()
        => JsonModels.Read<FilterSheetModel>(typeof(AnnotationFilterTests), nameof(AnnotationFilter_PhoneSheet_BuildsTheQuery));

    // ANN-FLT-01: Filter qualifiers, negation, OR, chips and count.
    // On nine own keys (a unit of execution and a second execution of the same subject and responsibility, with their
    // ancestors) every qualifier narrows the catalog to exactly the keys it names: subject, type with a negated OR,
    // key glob, ancestor, responsibility, context, unit and free text. The chips name the terms, a chip's remove button
    // drops its term from the box, and Clear empties the box and the URL. The two keys and the terms come from the JSON
    // model (AnnotationFilterTests.json).
    [Test]
    [MethodDataSource(nameof(Qualifiers))]
    [TestCase(110)]
    [UserRole(Role.Editor)]
    public async Task AnnotationFilter_Qualifiers_NarrowTheCatalog(AnnotationQualifiersModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("s", PlatformData.AnnotationPart());
        Placeholders.Set("r", PlatformData.AnnotationPart());
        Placeholders.Set("c2", PlatformData.AnnotationPart());
        Placeholders.Set("c1", PlatformData.AnnotationPart());
        Placeholders.Set("u", PlatformData.AnnotationPart());
        var model = Fill(declared);
        var (unitOfExecution, execution, terms) = model;
        var subject = execution.Split('.')[1];
        var annotations = new AnnotationsPage(App, Routes);
        await annotations.OpenAsync();
        await annotations.BulkCreateAsync(unitOfExecution, execution);
        await annotations.WaitForCatalogAsync();

        await Step(1, "Filter by the subject");
        await annotations.FilterAsync(terms.Subject);
        await Because("the count shows the subject's seven keys");
        await Expect(annotations.FilterCount).ToHaveTextAsync(AnnotationsPage.FilterCountOf(7));
        await Expect(annotations.FilterChip(terms.Subject)).ToHaveTextAsync($"subject: {subject}");

        await Step(2, "Filter the subject's executions");
        await annotations.FilterAsync($"{terms.Subject} {terms.Executions}");
        await Expect(annotations.FilterCount).ToHaveTextAsync(AnnotationsPage.FilterCountOf(2));
        await Expect(annotations.FilterChip(terms.Subject)).ToHaveTextAsync($"subject: {subject}");
        await Expect(annotations.FilterChip(terms.Executions)).ToHaveTextAsync($"type: {ValuesOf(terms.Executions)}");

        await Step(3, "Filter the subject without executions and contexts");
        await annotations.FilterAsync($"{terms.Subject} {terms.NotExecutionsOrContexts}");
        await Expect(annotations.FilterCount).ToHaveTextAsync(AnnotationsPage.FilterCountOf(3));
        await Expect(annotations.FilterChip(terms.NotExecutionsOrContexts)).ToHaveTextAsync($"not type: {ValuesOf(terms.NotExecutionsOrContexts)}");
        await ExpectRowsAsync(
            annotations,
            PlatformData.AncestorKey(execution, PlatformData.Subject),
            PlatformData.AncestorKey(execution, PlatformData.Usage),
            unitOfExecution);

        await Step(4, "Filter the subject's executions by key, then by usage");
        var firstExecution = PlatformData.AncestorKey(unitOfExecution, PlatformData.Execution);
        await annotations.FilterAsync(terms.Key);
        await ExpectRowsAsync(annotations, firstExecution, execution);
        await annotations.FilterAsync(terms.Ancestor);
        await ExpectRowsAsync(annotations, firstExecution, execution, unitOfExecution);

        await Step(5, "Filter by responsibility, then by context, then by unit");
        await annotations.FilterAsync(terms.Responsibility);
        await ExpectRowsAsync(
            annotations,
            PlatformData.AncestorKey(execution, PlatformData.Responsibility),
            PlatformData.AncestorKey(unitOfExecution, PlatformData.Unit),
            PlatformData.AncestorKey(execution, PlatformData.Usage),
            firstExecution,
            execution,
            unitOfExecution);
        await annotations.FilterAsync(terms.Context);
        await ExpectRowsAsync(annotations, PlatformData.AncestorKey(unitOfExecution, PlatformData.Context), firstExecution, unitOfExecution);
        await annotations.FilterAsync(terms.Unit);
        await ExpectRowsAsync(annotations, PlatformData.AncestorKey(unitOfExecution, PlatformData.Unit), unitOfExecution);

        await Step(6, "Type the second context as free text");
        await annotations.FilterAsync(terms.Text);
        await ExpectRowsAsync(annotations, PlatformData.AncestorKey(execution, PlatformData.Context), execution);

        await Step(7, "Filter the subject's executions, then remove the type term");
        await annotations.FilterAsync($"{terms.Subject} {terms.Executions}");
        await annotations.RemoveFilterTermButton(terms.Executions).ClickAsync();
        await Expect(annotations.Filter).ToHaveValueAsync(terms.Subject);
        await App.ExpectQueryAsync("q", terms.Subject);
        await Expect(annotations.FilterCount).ToHaveTextAsync(AnnotationsPage.FilterCountOf(7));

        await Step(8, "Click \"Clear the filter\"");
        await annotations.ClearFilterButton.ClickAsync();
        await Expect(annotations.Filter).ToHaveValueAsync(string.Empty);
        await App.ExpectQueryAsync("q", null);
        await Because("the count shows only the total");
        await Expect(annotations.FilterCount).ToHaveTextAsync(TotalOnly());
    }

    // ANN-FLT-02: Invalid filter terms warn and are ignored; the syntax examples fill the box.
    // A term with an unknown type, status or attribute, or without a value, shows its problem next to the chips and
    // filters nothing, so the count is the total of the total. An unknown qualifier searches its text and finds
    // nothing. The "Filter syntax" popover lists the qualifiers, and its example fills the box and the URL. The terms come
    // from the JSON model (AnnotationFilterTests.json).
    [Test]
    [MethodDataSource(nameof(InvalidTerms))]
    [TestCase(111)]
    public async Task AnnotationFilter_InvalidTerms_WarnAndAreIgnored(InvalidFilterTermsModel declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        Placeholders.Set("p", PlatformData.AnnotationPart());
        var model = Fill(declared);
        var annotations = new AnnotationsPage(App, Routes);
        await annotations.OpenAsync();

        await Step(1, "Filter by an unknown type");
        await annotations.FilterAsync(model.UnknownType);
        await Expect(annotations.FilterChip(model.UnknownType)).ToHaveTextAsync($"type: {ValuesOf(model.UnknownType)}");
        await Because("the warning is next to the chip of the term");
        await Expect(annotations.FilterNotice(model.UnknownType, $"Unknown type {ValuesOf(model.UnknownType)}.")).ToBeVisibleAsync();
        await Because("the term filters nothing, so every annotation is counted");
        await Expect(annotations.FilterCount).ToHaveTextAsync(TotalOfTotal());

        await Step(2, "Filter by an unknown status");
        await annotations.FilterAsync(model.UnknownStatus);
        await Expect(annotations.FilterNotice(model.UnknownStatus, "is: accepts active, disabled, scheduled, expired.")).ToBeVisibleAsync();

        await Step(3, "Filter by an unknown attribute");
        await annotations.FilterAsync(model.UnknownAttribute);
        await Expect(annotations.FilterNotice(model.UnknownAttribute, "has: accepts config, labels, values, docs, description.")).ToBeVisibleAsync();

        await Step(4, "Filter by a type without a value");
        await annotations.FilterAsync(model.WithoutValue);
        await Expect(annotations.FilterNotice(model.WithoutValue, $"{model.WithoutValue} needs a value.")).ToBeVisibleAsync();

        await Step(5, "Filter by an unknown qualifier");
        await annotations.FilterAsync(model.UnknownQualifier);
        await Expect(annotations.FilterNotice(model.UnknownQualifier, $"Unknown qualifier {model.UnknownQualifier.Split(':')[0]}: (searched as text).")).ToBeVisibleAsync();
        await Because("no annotation matches the searched text");
        await Expect(annotations.FilterCount).ToHaveTextAsync(AnnotationsPage.FilterCountOf(0));

        await Step(6, "Click \"Filter syntax\", then its example");
        const string example = "key:exe.*.payments.*";
        await annotations.FilterSyntaxButton.ClickAsync();
        await Expect(annotations.FilterSyntaxPopover).ToBeVisibleAsync();
        await Expect(annotations.FilterSyntaxQualifiers).ToHaveTextAsync(
            "Qualifiers: type, label, is, has, key, subject, responsibility, context, unit, ancestor. A comma means OR, - negates, quotes keep spaces; other words search name, key, title and description.");
        await annotations.FilterSyntaxExample(example).ClickAsync();
        await Expect(annotations.Filter).ToHaveValueAsync(example);
        await App.ExpectQueryAsync("q", example);
    }

    // ANN-FLT-03: Filters bottom sheet on a phone.
    // The sheet's toggles write the terms of a type, a status and the configuration into the filter, pressed while
    // their term is in it and listed under "Active filter"; removing a term there releases its toggle. Done applies
    // the box's text to the URL and shows the number of terms on "Filters", and "Clear all" empties both. The toggles
    // come from the JSON model (AnnotationFilterTests.json).
    [Test]
    [MethodDataSource(nameof(SheetToggles))]
    [TestCase(112)]
    [PhoneOnly]
    public async Task AnnotationFilter_PhoneSheet_BuildsTheQuery(FilterSheetModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        string[] terms = [.. model.Toggles.Select(toggle => ToggleTerms[toggle])];
        var removed = ToggleTerms[model.Removed];
        string[] kept = [.. terms.Where(term => term != removed)];
        var query = string.Join(' ', kept);
        var annotations = new AnnotationsPage(App, Routes);
        await annotations.OpenAsync();
        var sheet = annotations.FilterSheet;

        await Step(1, "Click \"Filters\"");
        await sheet.OpenAsync();
        await Expect(sheet.Root).ToHaveAccessibleDescriptionAsync("Narrow the annotations of this view.");

        await Step(2, "Click \"Executions\", \"Active\" and \"Has a configuration\"");
        foreach (var toggle in model.Toggles)
        {
            await sheet.Toggle(toggle).ClickAsync();
            await Expect(sheet.Toggle(toggle)).ToHaveAttributeAsync("aria-pressed", "true");
        }

        await Expect(sheet.ActiveFilterTerms).ToHaveTextAsync(terms);

        await Step(3, "Remove \"is:active\" under \"Active filter\"");
        await sheet.ActiveFilterTerm(removed).ClickAsync();
        await Expect(sheet.ActiveFilterTerms).ToHaveTextAsync(kept);
        await Expect(sheet.Toggle(model.Removed)).ToHaveAttributeAsync("aria-pressed", "false");

        await Step(4, "Click \"Done\"");
        await sheet.DoneAsync();
        await App.ExpectQueryAsync("q", query);
        await Expect(annotations.Filter).ToHaveValueAsync(query);
        await Because("\"Filters\" shows the number of terms");
        await Expect(sheet.OpenButton).ToHaveTextAsync($"{kept.Length}");

        await Step(5, "Open \"Filters\", click \"Clear all\" and \"Done\"");
        await sheet.OpenAsync();
        await sheet.ClearAllButton.ClickAsync();
        await sheet.DoneAsync();
        await App.ExpectQueryAsync("q", null);
        await Expect(annotations.Filter).ToHaveValueAsync(string.Empty);
    }

    // The rows (the phone's items) of the filtered catalog are exactly the keys, each once.
    private static async Task ExpectRowsAsync(AnnotationsPage annotations, params string[] keys)
    {
        await Expect(annotations.AnnotationRows).ToHaveCountAsync(keys.Length);
        foreach (var key in keys)
        {
            await Expect(annotations.Item(key)).ToHaveCountAsync(1);
        }
    }

    // The values of a term as its chip shows them: "exe or cnt" of "-type:exe,cnt".
    private static string ValuesOf(string term)
    {
        return term[(term.IndexOf(':') + 1)..].Replace(",", " or ", StringComparison.Ordinal);
    }

    // A term that filters nothing: every annotation is shown.
    [GeneratedRegex(@"^([\d,]+) of \1$")]
    private static partial Regex TotalOfTotal();

    // Without a term the count is the total alone.
    [GeneratedRegex(@"^[\d,]+$")]
    private static partial Regex TotalOnly();
}
