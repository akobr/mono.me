using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace _42.Platform.UI.Admin.Automation.Pages;

// The Annotations section's members of the annotations page: the filter's count, chips, notice and syntax popover, the
// rows of the grid (from 768 px) or the list, the tree's controls (desktop grid only), the row checkboxes and sorting
// of the grid, the empty state's buttons, the bulk bar and the phone's filter sheet.
public sealed partial class AnnotationsPage
{
    // The count of the filter bar: the total ("367") without a filter term, "<shown> of <total>" ("7 of 367", with
    // thousands separators) with any. The only span that is a live region on the page.
    public ILocator FilterCount => app.Page.Locator("span[aria-live=\"polite\"]").Describe("the filter's count");

    public ILocator AnnotationGrid => app.Page.GetByRole(AriaRole.Grid, new() { Name = "Annotations", Exact = true });

    public ILocator AnnotationList => app.Page.GetByRole(AriaRole.List, new() { Name = "Annotations", Exact = true });

    // The rows of annotations in view: the grid's rows with a "Select <key>" checkbox (not its header, its separators
    // and the virtualizer's spacers), or the list's items on a phone. In the tree an annotation has a row per path.
    public ILocator AnnotationRows => HasGrid
        ? AnnotationGrid.GetByRole(AriaRole.Row).Filter(new() { Has = app.Page.GetByRole(AriaRole.Checkbox, new() { NameRegex = RowCheckboxName() }) }).Describe("the grid's rows of annotations")
        : AnnotationList.GetByRole(AriaRole.Listitem).Describe("the list's annotations");

    // The grid's or the list's text when no annotation matches the filter.
    public ILocator NoMatchingAnnotations => app.Page.GetByText("No annotations match the filter.", new() { Exact = true });

    // Only while the filter has text.
    public ILocator ClearFilterButton => app.Page.GetByRole(AriaRole.Button, new() { Name = "Clear the filter", Exact = true });

    public ILocator FilterSyntaxButton => app.Page.GetByRole(AriaRole.Button, new() { Name = "Filter syntax", Exact = true });

    // The popover of "Filter syntax": its title, the qualifiers and the example buttons.
    public ILocator FilterSyntaxPopover => app.Page.GetByRole(AriaRole.Dialog).Filter(new() { Has = app.Page.GetByText("Filter syntax", new() { Exact = true }) });

    // The popover's paragraph of the qualifiers ("Qualifiers: type, label, is, …"); its text starts with a space of the
    // template, so a substring.
    public ILocator FilterSyntaxQualifiers => FilterSyntaxPopover.GetByText("Qualifiers: ");

    // The tabs "Grid" and "Tree" of the grid (from 768 px); Tree adds ?mode=tree. Its "List mode" label stays on the
    // tabs' root, so the tablist itself is found by its tab "Grid".
    public ILocator ListModeTabs => app.Page.GetByRole(AriaRole.Tablist).Filter(new() { Has = app.Page.GetByRole(AriaRole.Tab, new() { Name = "Grid", Exact = true }) });

    // "By subject" or "By responsibility" (?by=responsibility), in tree mode only.
    public ILocator TreePerspective => app.Page.GetByRole(AriaRole.Combobox, new() { Name = "Tree perspective", Exact = true });

    public ILocator ExpandAllButton => app.Page.GetByRole(AriaRole.Button, new() { Name = "Expand all", Exact = true });

    public ILocator CollapseAllButton => app.Page.GetByRole(AriaRole.Button, new() { Name = "Collapse all", Exact = true });

    // The grid header's checkbox of every row in view.
    public ILocator SelectAllRowsCheckbox => app.Page.GetByRole(AriaRole.Checkbox, new() { Name = "Select all rows", Exact = true });

    // The bulk bar of the selected rows (the grid, Contributors and up).
    public AnnotationBulkBar BulkBar => new(app);

    // The filter's bottom sheet below 768 px.
    public AnnotationFilterSheet FilterSheet => new(app);

    // The screen readers' announcement of the row under the keyboard cursor (J and K on the grid), "<Name>, <key>": the
    // page's polite live paragraph, not the filter count (a span) nor the detail's "Counting descendants…" (a test id).
    public ILocator ActiveRowAnnouncement => app.Page.Locator("p[aria-live=\"polite\"]:not([data-testid])").Describe("the announcement of the active row");

    // The empty state of a view without annotations: the heading's block with its text and the buttons "New
    // annotation" and "Bulk create" for Contributors and up (the navbar has buttons of the same names).
    public ILocator EmptyStateBlock => EmptyState.Locator("xpath=..").Describe("the empty state");

    public ILocator EmptyStateButton(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return EmptyStateBlock.GetByRole(AriaRole.Button, new() { Name = name, Exact = true });
    }

    // FilterCount's "<shown> of <total>" with a filter term, whatever the view's total.
    public static Regex FilterCountOf(int shown)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(shown);
        return new Regex(string.Create(CultureInfo.InvariantCulture, $@"^{shown:N0} of [\d,]+$"));
    }

    // The chip of a filter term ("subject: <s>", "not type: exe or cnt"), found by its button "Remove <raw term>".
    public ILocator FilterChip(string rawTerm)
    {
        return RemoveFilterTermButton(rawTerm).Locator("xpath=..").Describe($"the chip of {rawTerm}");
    }

    // The chip's remove button, "Remove <raw term>" (e.g. "Remove type:exe"); the phone sheet's terms have the same
    // names while the sheet is open.
    public ILocator RemoveFilterTermButton(string rawTerm)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rawTerm);
        return app.Page.GetByRole(AriaRole.Button, new() { Name = $"Remove {rawTerm}", Exact = true });
    }

    // The first parse error of the filter ("Unknown type foo.", "type: needs a value."), in the row of the chips: found
    // from the refused term's own chip, so it is next to it.
    public ILocator FilterNotice(string rawTerm, string message)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(message);
        return FilterChip(rawTerm).Locator("xpath=..").Describe("the row of the filter's chips").GetByText(message, new() { Exact = true });
    }

    // An example of the open "Filter syntax" popover ("key:exe.*.payments.*"); a click fills the filter with it.
    public ILocator FilterSyntaxExample(string example)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(example);
        return FilterSyntaxPopover.GetByRole(AriaRole.Button, new() { Name = example, Exact = true });
    }

    // The tab "Grid" or "Tree".
    public ILocator ListModeTab(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return ListModeTabs.GetByRole(AriaRole.Tab, new() { Name = name, Exact = true });
    }

    // The checkbox of a row, "Select <key>"; in the tree every copy of the key has one, and all follow one click.
    public ILocator RowCheckbox(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        return app.Page.GetByRole(AriaRole.Checkbox, new() { Name = $"Select {key}", Exact = true });
    }

    // The header button that sorts by a column ("Sort by Key"): ascending, descending, then unsorted.
    public ILocator SortButton(string column)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(column);
        return app.Page.GetByRole(AriaRole.Button, new() { Name = $"Sort by {column}", Exact = true });
    }

    // The cell of a column ("Status", "Labels", "Title", …) in the row of a key in the grid, by the column's header,
    // which moves with the visible columns.
    public async Task<ILocator> GridCellAsync(string key, string column)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(column);

        var headers = await AnnotationGrid.GetByRole(AriaRole.Columnheader).AllInnerTextsAsync();
        var index = headers.Select(header => header.Trim()).ToList().IndexOf(column);
        if (index < 0)
        {
            throw new ArgumentException($"The grid has no column '{column}'; its columns are {string.Join(", ", headers.Select(header => $"'{header.Trim()}'"))}.", nameof(column));
        }

        return Item(key).GetByRole(AriaRole.Gridcell).Nth(index);
    }

    // Switches the tree's perspective ("By subject", "By responsibility").
    public async Task SelectTreePerspectiveAsync(string perspective)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(perspective);

        await TreePerspective.ClickAsync();
        await app.Page.GetByRole(AriaRole.Option, new() { Name = perspective, Exact = true }).ClickAsync();
        await Expect(TreePerspective).ToContainTextAsync(perspective);
    }

    // Opens the detail of a listed key (filter first) as a user does: the grid's Name cell, pinned left, because an
    // open overlay detail covers the right of the grid; the list item's button on a phone. Returns on its URL.
    public async Task OpenAnnotationFromListAsync(string key)
    {
        await AnnotationOpener(key).ClickAsync();
        await app.ExpectAtAsync(routes.Annotation(key));
    }

    // What opens a listed key's detail: the grid's Name cell (pinned left, beside an open overlay detail), or the list
    // item's button on a phone. Clicking it while the open detail has unsaved changes asks "Discard changes?" first.
    public ILocator AnnotationOpener(string key)
    {
        var item = Item(key).First;

        // The pinned columns lead: select, Type, Name.
        return HasGrid ? item.GetByRole(AriaRole.Gridcell).Nth(2) : item.GetByRole(AriaRole.Button);
    }

    // "Select <key>" of a row, not "Select all rows".
    [GeneratedRegex(@"^Select [a-zA-Z]{3}\.")]
    private static partial Regex RowCheckboxName();
}
