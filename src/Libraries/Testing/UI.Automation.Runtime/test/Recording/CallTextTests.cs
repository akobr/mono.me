using System.Text.Json;
using _42.Testing.UI.Automation.Runtime.Recording;

namespace _42.Testing.UI.Automation.Runtime.UnitTests.Recording;

public sealed class CallTextTests
{
    [Fact]
    public void Describe_ReadsTheActionsAUserDoes()
    {
        Action("click", new { selector = "internal:role=button[name=\"Bulk create\"i]" }).Text.ShouldBe("click button \"Bulk create\"");
        Action("dblclick", new { selector = "internal:role=row" }).Text.ShouldBe("double-click row");
        Action("check", new { selector = "internal:label=\"Active\"i" }).Text.ShouldBe("check field \"Active\"");
        Action("press", new { selector = "internal:label=\"Keys\"i", key = "Enter" }).Text.ShouldBe("press Enter in field \"Keys\"");
        Action("type", new { selector = "internal:label=\"Keys\"i", text = "-x" }).Text.ShouldBe("type \"-x\" into field \"Keys\"");
        Action("selectOption", new { selector = "internal:label=\"Zone\"i", options = new[] { new { valueOrLabel = "UTC" } } }).Text.ShouldBe("select \"UTC\" in field \"Zone\"");
    }

    [Fact]
    public void Describe_AFill_ShowsTheValue_OrClearsTheField()
    {
        var fill = Action("fill", new { selector = "internal:label=\"Keys\"i", value = "rst.spike" });
        fill.Kind.ShouldBe(CallText.ActionKind);
        fill.Name.ShouldBe("fill");
        fill.Target.ShouldBe("field \"Keys\"");
        fill.Value.ShouldBe("rst.spike");
        fill.Text.ShouldBe("fill field \"Keys\" with \"rst.spike\"");

        Action("fill", new { selector = "internal:label=\"Keys\"i", value = string.Empty }).Text.ShouldBe("clear field \"Keys\"");
    }

    [Fact]
    public void Describe_MasksWhatIsTypedIntoAPasswordField_AndRedactsTheRest()
    {
        var password = Action("fill", new { selector = "internal:label=\"Password\"i", value = "S3cret-Pa55word" });
        var secret = CallText.Describe(Call("Frame", "fill", new { selector = "internal:label=\"Token\"i", value = "tok-123456" }), text => text!.Replace("tok-123456", "***", StringComparison.Ordinal))!;

        password.Value.ShouldBe("***");
        password.Text.ShouldBe("fill field \"Password\" with \"***\"");
        secret.Text.ShouldBe("fill field \"Token\" with \"***\"");
    }

    [Fact]
    public void Describe_RedactsTheSelectedOptions()
    {
        var selected = CallText.Describe(Call("Frame", "selectOption", new { selector = "internal:label=\"Token\"i", options = new[] { new { valueOrLabel = "tok-123456" } } }), text => text!.Replace("tok-123456", "***", StringComparison.Ordinal))!;

        selected.Value.ShouldBe("\"***\"");
        selected.Text.ShouldBe("select \"***\" in field \"Token\"");
    }

    [Fact]
    public void Describe_AGoto_OpensTheAddressWithoutItsQuery()
    {
        var open = Action("goto", new { url = "acme/billing/default/annotations?mock-scenario=default#top" });

        open.Text.ShouldBe("open acme/billing/default/annotations (its query is left out)");
        open.Value.ShouldBe("acme/billing/default/annotations");
        open.Target.ShouldBe("the page");
    }

    [Theory]
    [InlineData("orgs", "open orgs")]
    [InlineData("orgs#top", "open orgs")]
    [InlineData("callback?code=01JB", "open callback (its query is left out)")]
    public void Describe_AGoto_SaysWhenItLeavesAQueryOut(string url, string text)
    {
        Action("goto", new { url }).Text.ShouldBe(text);
    }

    [Theory]
    [InlineData("to.be.visible", false, null, false, "button \"Save\" is visible")]
    [InlineData("to.be.visible", true, null, false, "button \"Save\" is not visible")]
    [InlineData("to.be.hidden", false, null, false, "button \"Save\" is hidden")]
    [InlineData("to.be.enabled", false, null, false, "button \"Save\" is enabled")]
    [InlineData("to.have.text", false, "Created 1 annotation.", false, "button \"Save\" has the text \"Created 1 annotation.\"")]
    [InlineData("to.have.text", true, "Created", false, "button \"Save\" does not have the text \"Created\"")]
    [InlineData("to.have.text", false, "New", true, "button \"Save\" contains \"New\"")]
    [InlineData("to.have.text", true, "New", true, "button \"Save\" does not contain \"New\"")]
    [InlineData("to.have.value", false, "rst.x", false, "button \"Save\" has the value \"rst.x\"")]
    [InlineData("to.have.value", true, "", false, "button \"Save\" is not empty")]
    [InlineData("to.have.accessible.description", false, "In acme", false, "button \"Save\" has the description \"In acme\"")]
    [InlineData("to.something.new", false, null, false, "button \"Save\" to.something.new")]
    public void Describe_ReadsAVerification(string expression, bool isNot, string? expected, bool substring, string text)
    {
        var fixture = new Fakes.TraceFixture();
        fixture.Expect("internal:role=button[name=\"Save\"i]", expression, 10, 20, expected: expected, isNot: isNot, substring: substring, title: "Expect \"ToHaveTextAsync\"");
        var call = TraceReader.Parse(fixture.Lines).Calls.Single();

        var description = CallText.Describe(call)!;

        description.Kind.ShouldBe(CallText.VerificationKind);
        description.Name.ShouldBe("toHaveText");
        description.Negated.ShouldBe(isNot);
        description.Text.ShouldBe(text);
    }

    // ToBeCheckedAsync(new() { Checked = false }) has the name of the opposite check and its value in expectedValue, as
    // Playwright 1.63 writes it; Not turns it once more.
    [Theory]
    [InlineData(null, null, false, "is checked")]
    [InlineData(null, null, true, "is not checked")]
    [InlineData("checked", true, false, "is checked")]
    [InlineData("checked", true, true, "is not checked")]
    [InlineData("checked", false, false, "is not checked")]
    [InlineData("checked", false, true, "is checked")]
    [InlineData("indeterminate", true, false, "is indeterminate")]
    [InlineData("indeterminate", true, true, "is not indeterminate")]
    public void Describe_ReadsTheExpectedValueOfACheckedState(string? option, bool? value, bool isNot, string text)
    {
        object expected = option is null ? new { a = Array.Empty<object>(), id = 1 } : new { o = new[] { new { k = option, v = new { b = value } } }, id = 1 };
        var description = CallText.Describe(Call(
            "Frame",
            "expect",
            new { selector = "internal:label=\"API key\"i", expression = "to.be.checked", expectedNumber = 0, expectedValue = new { value = expected, handles = Array.Empty<object>() }, isNot },
            "Expect \"ToBeCheckedAsync\""))!;

        description.Text.ShouldBe($"field \"API key\" {text}");
        description.Negated.ShouldBe(isNot);
    }

    [Theory]
    [InlineData("to.be.readonly", false, "is read-only")]
    [InlineData("to.be.readonly", true, "is not read-only")]
    [InlineData("to.be.detached", false, "is not in the page")]
    [InlineData("to.be.detached", true, "is in the page")]
    public void Describe_ReadsTheOppositeStates(string expression, bool isNot, string text)
    {
        CallText.Describe(Call("Frame", "expect", new { selector = "internal:label=\"Name\"i", expression, isNot }))!.Text.ShouldBe($"field \"Name\" {text}");
    }

    [Fact]
    public void Describe_ACheckOfTheTest_IsAVerificationWithItsSentence()
    {
        var check = CallText.Describe(
            Call("Tracing", "tracingGroup", new { }, "Verify: the page copied \"tok-123456\""),
            text => text!.Replace("tok-123456", "***", StringComparison.Ordinal))!;

        check.Kind.ShouldBe(CallText.VerificationKind);
        check.Name.ShouldBe("verify");
        check.Text.ShouldBe("the page copied \"***\"");
    }

    [Fact]
    public void Describe_ReadsACount_AndARegularExpression()
    {
        var count = CallText.Describe(Call("Frame", "expect", new { selector = "internal:role=region[name=\"Notifications\"i] >> li", expression = "to.have.count", expectedNumber = 0, isNot = false }, "Expect \"ToHaveCountAsync\""))!;
        var rows = CallText.Describe(Call("Frame", "expect", new { selector = "internal:role=row", expression = "to.have.count", expectedNumber = 8, isNot = false }, "Expect \"ToHaveCountAsync\""))!;
        var regex = CallText.Describe(Call("Frame", "expect", new { selector = "span", expression = "to.have.text", expectedText = new[] { new { regexSource = "^7 of [\\d,]+$", regexFlags = string.Empty } }, isNot = false }, "Expect \"ToHaveTextAsync\""))!;

        count.Text.ShouldBe("region \"Notifications\" › li has no matches");
        count.Name.ShouldBe("toHaveCount");
        rows.Text.ShouldBe("row has 8 matches");
        regex.Text.ShouldBe("span has the text /^7 of [\\d,]+$/");
    }

    [Fact]
    public void Describe_AnExpectOfThePage_NamesThePage()
    {
        var url = CallText.Describe(Call("Frame", "expect", new { expression = "to.have.url", expectedText = new[] { new { @string = "https://admin.example.test/orgs" } }, isNot = false }, "Expect \"ToHaveURLAsync\""))!;

        url.Text.ShouldBe("the page has the URL \"https://admin.example.test/orgs\"");
        url.Name.ShouldBe("toHaveURL");
    }

    [Theory]
    [InlineData("Frame", "evaluateExpression")]
    [InlineData("Frame", "waitForSelector")]
    [InlineData("Route", "fulfill")]
    [InlineData("Tracing", "tracingGroup")]
    [InlineData("Page", "screencastStart")]
    public void Describe_LeavesOutWhatIsNotAnActionOrAVerification(string @class, string method)
    {
        CallText.Describe(Call(@class, method, new { selector = "internal:role=row" })).ShouldBeNull();
    }

    // The three calls of the output model's ARIA snapshot (Locator.CountAsync, EvaluateAllAsync on the password fields,
    // AriaSnapshotAsync) are no event of the timeline and no caption.
    [Theory]
    [InlineData("queryCount")]
    [InlineData("evalOnSelectorAll")]
    [InlineData("ariaSnapshot")]
    public void Describe_LeavesOutTheCallsOfAnAriaSnapshot(string method)
    {
        CallText.Describe(Call("Frame", method, new { selector = "main >> nth=0", expression = "elements => elements.map(element => element.value)" })).ShouldBeNull();
    }

    [Fact]
    public void Describe_ReadsTheKeyboard()
    {
        CallText.Describe(Call("Page", "keyboardPress", new { key = "Escape" }))!.Text.ShouldBe("press Escape");
        CallText.Describe(Call("Page", "keyboardType", new { text = "abc" }))!.Text.ShouldBe("type \"abc\"");
    }

    private static CallDescription Action(string method, object parameters)
    {
        var description = CallText.Describe(Call("Frame", method, parameters));
        description.ShouldNotBeNull();
        description.Kind.ShouldBe(CallText.ActionKind);
        return description;
    }

    private static TraceCall Call(string @class, string method, object parameters, string? title = null)
    {
        return new TraceCall("call@1", null, @class, method, title, JsonSerializer.SerializeToElement(parameters), 10, 20, null);
    }
}
