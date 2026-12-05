using _42.Testing.UI.Automation.Runtime.Recording;

namespace _42.Testing.UI.Automation.Runtime.UnitTests.Recording;

public sealed class SelectorTextTests
{
    [Theory]
    [InlineData("internal:role=button[name=\"Create 1 annotation\"i]", "button \"Create 1 annotation\"")]
    [InlineData("internal:role=button[name=\"Save\"s]", "button \"Save\"")]
    [InlineData("internal:role=row", "row")]
    [InlineData("internal:role=heading[include-hidden=true][name=\"Error\"]", "heading \"Error\"")]
    [InlineData("internal:role=heading[name=\"Keys\"i][level=2]", "heading \"Keys\" (level 2)")]
    [InlineData("internal:role=checkbox[checked=true][name=\"Select all\"i]", "checkbox \"Select all\" (checked)")]
    [InlineData("internal:role=button[name=/^User menu for /]", "button /^User menu for /")]
    [InlineData("internal:role=button[name=/Save[12]/i]", "button /Save[12]/i")]
    [InlineData("internal:label=\"Keys\"i", "field \"Keys\"")]
    [InlineData("internal:text=\"This text is not there\"i", "text \"This text is not there\"")]
    [InlineData("internal:text=/^(Created \\d|None)/", "text /^(Created \\d|None)/")]
    [InlineData("internal:testid=[data-testid=\"annotation-identity\"s]", "test id \"annotation-identity\"")]
    [InlineData("internal:attr=[placeholder=\"Filter\"i]", "field with placeholder \"Filter\"")]
    [InlineData("internal:attr=[alt=\"Logo\"i]", "image \"Logo\"")]
    [InlineData("#toast", "#toast")]
    [InlineData("span[aria-live=\"polite\"]", "span[aria-live=\"polite\"]")]
    public void Describe_ReadsEachKindOfPart(string selector, string expected)
    {
        SelectorText.Describe(selector).ShouldBe(expected);
    }

    [Fact]
    public void Describe_JoinsAChain_AndAttachesItsFilters()
    {
        const string selector = "internal:role=dialog[name=\"Bulk create annotations\"i] >> internal:role=region[name=\"Review\"i] >> internal:role=row >> internal:has-text=\"rst.x\"i >> nth=0";

        SelectorText.Describe(selector).ShouldBe("dialog \"Bulk create annotations\" › region \"Review\" › row with text \"rst.x\" (first)");
    }

    [Fact]
    public void Describe_ReadsTheNestedSelectorsOfOrAndHas()
    {
        const string selector = "internal:role=button[name=\"Reload the catalog\"i] >> internal:or=\"internal:role=heading[name=\\\"The catalog could not be loaded\\\"]\" >> nth=-1";
        const string has = "internal:role=grid[name=\"Annotations\"i] >> internal:role=row >> internal:has=\"internal:text=\\\"rst.x\\\"s\"";

        SelectorText.Describe(selector).ShouldBe("button \"Reload the catalog\" or heading \"The catalog could not be loaded\" (last)");
        SelectorText.Describe(has).ShouldBe("grid \"Annotations\" › row with text \"rst.x\"");
    }

    [Fact]
    public void Describe_PrefersTheLocatorsDescription_OverWhatComesBeforeIt()
    {
        SelectorText.Describe("internal:role=status >> internal:describe=\"Bulk create result\"").ShouldBe("Bulk create result");
        SelectorText.Describe("internal:role=dialog >> internal:describe=\"the dialog\" >> internal:role=button[name=\"Done\"i]").ShouldBe("the dialog › button \"Done\"");
    }

    [Fact]
    public void Describe_DoesNotSplitInsideAQuotedName()
    {
        SelectorText.Describe("internal:role=button[name=\"a >> b\"i]").ShouldBe("button \"a >> b\"");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void Describe_NamesThePage_WithoutASelector(string? selector)
    {
        SelectorText.Describe(selector).ShouldBe("the page");
    }

    [Theory]
    [InlineData("nth=1", "(#2)")]
    [InlineData("internal:control=enter-frame >> internal:role=button[name=\"Pay\"i]", "button \"Pay\"")]
    public void Describe_KeepsWhatHasNoPartBefore_AndSkipsFrames(string selector, string expected)
    {
        SelectorText.Describe(selector).ShouldBe(expected);
    }
}
