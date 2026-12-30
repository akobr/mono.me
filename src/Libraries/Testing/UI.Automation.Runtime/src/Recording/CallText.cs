using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace _42.Testing.UI.Automation.Runtime.Recording;

// The calls of a trace that the timeline shows, as people read them: the actions a user does (Frame.click, fill, type,
// press, goto, check, selectOption, hover, …; Page.keyboardPress and keyboardType) and the verifications (Frame.expect,
// one per Expect(…) of Playwright's assertions, and the tracing group of a TestScope.VerifyAsync). Every other call
// (evaluations, waits, routes, the other tracing groups, the screencast) is null. Values pass through redact; what is
// typed into a field whose selector names a password is ***.
public static partial class CallText
{
    public const string ActionKind = "action";
    public const string VerificationKind = "verification";

    // The name of a verification of TestScope.VerifyAsync, which has the test's sentence instead of an assertion (as in a
    // terminal recording, TerminalComposer.VerifyAction).
    public const string VerifyName = "verify";

    private const string Masked = "***";

    // What a recording says for an address without its query.
    private const string QueryLeftOut = " (its query is left out)";

    public static CallDescription? Describe(TraceCall call, Func<string?, string>? redact = null)
    {
        ArgumentNullException.ThrowIfNull(call);
        redact ??= static text => text ?? string.Empty;

        if (call.Class == "Frame" && call.Method == "expect")
        {
            return Verification(call, redact);
        }

        if (TimelineBuilder.IsVerify(call))
        {
            return new CallDescription(VerificationKind, VerifyName, "the test", null, redact(call.Title![TimelineBuilder.VerifyMarker.Length..]), null, null);
        }

        return call.Class switch
        {
            "Frame" => FrameAction(call, redact),
            "Page" => PageAction(call, redact),
            _ => null,
        };
    }

    private static CallDescription? FrameAction(TraceCall call, Func<string?, string> redact)
    {
        var selector = call.Param("selector");
        var target = SelectorText.Describe(selector);
        var secret = IsSecretField(selector);

        string? Value(string name)
        {
            var value = call.Param(name);
            return value is null ? null : secret ? Masked : redact(value);
        }

        var (name, value, text) = call.Method switch
        {
            "goto" => ("goto", Address(redact(call.Param("url"))), Open(redact(call.Param("url")))),
            "click" => ("click", null, $"click {target}"),
            "dblclick" => ("dblclick", null, $"double-click {target}"),
            "tap" => ("tap", null, $"tap {target}"),
            "hover" => ("hover", null, $"hover over {target}"),
            "check" => ("check", null, $"check {target}"),
            "uncheck" => ("uncheck", null, $"uncheck {target}"),
            "fill" => Value("value") is { Length: > 0 } filled
                ? ("fill", filled, $"fill {target} with {Quote(filled)}")
                : ("fill", string.Empty, $"clear {target}"),
            "type" => ("type", Value("text"), $"type {Quote(Value("text"))} into {target}"),
            "press" => ("press", call.Param("key"), $"press {call.Param("key")} in {target}"),
            "selectOption" => ("selectOption", Options(call.Params, redact), $"select {Options(call.Params, redact)} in {target}"),
            "setInputFiles" => ("setInputFiles", null, $"upload files to {target}"),
            "dragAndDrop" => ("dragAndDrop", null, $"drag {SelectorText.Describe(call.Param("source"))} to {SelectorText.Describe(call.Param("target"))}"),
            _ => (null, null, null),
        };

        return name is null ? null : new CallDescription(ActionKind, name, call.Method == "goto" ? "the page" : target, value, text!, null, null);
    }

    private static CallDescription? PageAction(TraceCall call, Func<string?, string> redact)
    {
        return call.Method switch
        {
            "keyboardPress" => new CallDescription(ActionKind, "press", "the page", call.Param("key"), $"press {call.Param("key")}", null, null),
            "keyboardType" or "keyboardInsertText" => new CallDescription(ActionKind, "type", "the page", redact(call.Param("text")), $"type {Quote(redact(call.Param("text")))}", null, null),
            _ => null,
        };
    }

    private static CallDescription Verification(TraceCall call, Func<string?, string> redact)
    {
        var selector = call.Param("selector");
        var target = SelectorText.Describe(selector);
        var expression = call.Param("expression") ?? "expect";
        var negated = call.Params.ValueKind == JsonValueKind.Object && call.Params.TryGetProperty("isNot", out var isNot) && isNot.ValueKind == JsonValueKind.True;
        var expected = Expected(call.Params, redact);
        var argument = call.Param("expressionArg");
        var (positive, negative) = Phrase(expression, expected, argument, call.Params);
        var phrase = negated ? negative : positive;
        return new CallDescription(VerificationKind, AssertionName(call.Title, expression), target, null, $"{target} {phrase}", expected, negated);
    }

    // What the verification says, without and with Not.
    private static (string Positive, string Negative) Phrase(string expression, string? expected, string? argument, JsonElement parameters)
    {
        var value = expected ?? "\"\"";
        var substring = Flag(parameters, "matchSubstring");
        return expression switch
        {
            "to.be.attached" => ("is in the page", "is not in the page"),
            "to.be.detached" => ("is not in the page", "is in the page"),
            "to.be.checked" => Checked(parameters),
            "to.be.unchecked" => ("is not checked", "is checked"),
            "to.be.disabled" => ("is disabled", "is not disabled"),
            "to.be.editable" => ("is editable", "is not editable"),
            "to.be.readonly" => ("is read-only", "is not read-only"),
            "to.be.empty" => ("is empty", "is not empty"),
            "to.be.enabled" => ("is enabled", "is not enabled"),
            "to.be.focused" => ("has the focus", "does not have the focus"),
            "to.be.hidden" => ("is hidden", "is not hidden"),
            "to.be.in.viewport" => ("is in view", "is not in view"),
            "to.be.visible" => ("is visible", "is not visible"),
            "to.contain.class" => ($"has the class {value}", $"does not have the class {value}"),
            "to.have.accessible.description" => ($"has the description {value}", $"does not have the description {value}"),
            "to.have.accessible.name" => ($"has the accessible name {value}", $"does not have the accessible name {value}"),
            "to.have.accessible.error.message" => ($"has the error message {value}", $"does not have the error message {value}"),
            "to.have.attribute" => ($"has the attribute {argument}", $"does not have the attribute {argument}"),
            "to.have.attribute.value" => ($"has {argument} {value}", $"does not have {argument} {value}"),
            "to.have.class" => ($"has the class {value}", $"does not have the class {value}"),
            "to.have.count" => Count(parameters),
            "to.have.css" => ($"has the style {argument}: {value}", $"does not have the style {argument}: {value}"),
            "to.have.id" => ($"has the id {value}", $"does not have the id {value}"),
            "to.have.property" => ($"has the property {argument}", $"does not have the property {argument}"),
            "to.have.role" => ($"has the role {value}", $"does not have the role {value}"),
            "to.have.text" when expected is "\"\"" => ("has no text", "has a text"),
            "to.have.text" when substring => ($"contains {value}", $"does not contain {value}"),
            "to.have.text" => ($"has the text {value}", $"does not have the text {value}"),
            "to.have.text.array" => ($"has the texts {value}", $"does not have the texts {value}"),
            "to.contain.text.array" => ($"contains the texts {value}", $"does not contain the texts {value}"),
            "to.have.title" => ($"has the title {value}", $"does not have the title {value}"),
            "to.have.url" => ($"has the URL {value}", $"does not have the URL {value}"),
            "to.have.value" when expected is "\"\"" => ("is empty", "is not empty"),
            "to.have.value" => ($"has the value {value}", $"does not have the value {value}"),
            "to.have.values" => ($"has the values {value}", $"does not have the values {value}"),
            "to.match.aria" => ("matches its aria snapshot", "does not match its aria snapshot"),
            _ => (expression, $"not {expression}"),
        };
    }

    // ToBeChecked has its options in expectedValue: Checked = false expects the opposite of the expression's name. The
    // value is Playwright's serialized argument, { "value": { "o": [{ "k": "checked", "v": { "b": false } }] } }, with an
    // empty "a" instead of "o" without options.
    private static (string Positive, string Negative) Checked(JsonElement parameters)
    {
        return Option(parameters, "indeterminate") is true
            ? ("is indeterminate", "is not indeterminate")
            : Option(parameters, "checked") is false ? ("is not checked", "is checked") : ("is checked", "is not checked");
    }

    // A true or false of the assertion's options (expectedValue); null when the call did not give it.
    private static bool? Option(JsonElement parameters, string name)
    {
        if (parameters.ValueKind != JsonValueKind.Object
            || !parameters.TryGetProperty("expectedValue", out var expected) || expected.ValueKind != JsonValueKind.Object
            || !expected.TryGetProperty("value", out var value) || value.ValueKind != JsonValueKind.Object
            || !value.TryGetProperty("o", out var members) || members.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        foreach (var member in members.EnumerateArray())
        {
            if (member.ValueKind == JsonValueKind.Object
                && member.TryGetProperty("k", out var key) && key.ValueKind == JsonValueKind.String && key.ValueEquals(name)
                && member.TryGetProperty("v", out var option) && option.ValueKind == JsonValueKind.Object
                && option.TryGetProperty("b", out var flag) && flag.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                return flag.GetBoolean();
            }
        }

        return null;
    }

    private static (string Positive, string Negative) Count(JsonElement parameters)
    {
        var count = parameters.ValueKind == JsonValueKind.Object && parameters.TryGetProperty("expectedNumber", out var number) && number.ValueKind == JsonValueKind.Number
            ? number.GetDouble().ToString(CultureInfo.InvariantCulture)
            : "?";
        return count switch
        {
            "0" => ("has no matches", "has matches"),
            "1" => ("has 1 match", "does not have 1 match"),
            _ => ($"has {count} matches", $"does not have {count} matches"),
        };
    }

    // The expected text(s) as they read: "text", /regex/flags; several joined with ", ".
    private static string? Expected(JsonElement parameters, Func<string?, string> redact)
    {
        if (parameters.ValueKind != JsonValueKind.Object || !parameters.TryGetProperty("expectedText", out var texts) || texts.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var values = new List<string>();
        foreach (var text in texts.EnumerateArray())
        {
            if (text.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            if (text.TryGetProperty("regexSource", out var source) && source.ValueKind == JsonValueKind.String)
            {
                var flags = text.TryGetProperty("regexFlags", out var regexFlags) && regexFlags.ValueKind == JsonValueKind.String ? regexFlags.GetString() : string.Empty;
                values.Add($"/{redact(source.GetString())}/{flags}");
            }
            else if (text.TryGetProperty("string", out var value) && value.ValueKind == JsonValueKind.String)
            {
                values.Add(Quote(redact(value.GetString())));
            }
        }

        return values.Count == 0 ? null : string.Join(", ", values);
    }

    private static bool Flag(JsonElement parameters, string name)
    {
        if (parameters.ValueKind != JsonValueKind.Object || !parameters.TryGetProperty("expectedText", out var texts) || texts.ValueKind != JsonValueKind.Array)
        {
            return false;
        }

        return texts.EnumerateArray().Any(text => text.ValueKind == JsonValueKind.Object && text.TryGetProperty(name, out var flag) && flag.ValueKind == JsonValueKind.True);
    }

    // The selected labels or values, each through redact (the value of the timeline is not redacted afterwards).
    private static string? Options(JsonElement parameters, Func<string?, string> redact)
    {
        if (parameters.ValueKind != JsonValueKind.Object || !parameters.TryGetProperty("options", out var options) || options.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var values = options.EnumerateArray()
            .Select(option => option.ValueKind == JsonValueKind.Object
                ? new[] { "valueOrLabel", "label", "value" }.Select(name => option.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null).FirstOrDefault(value => value is not null)
                : null)
            .Where(value => value is not null)
            .Select(value => Quote(redact(value)))
            .ToList();
        return values.Count == 0 ? null : string.Join(", ", values);
    }

    // Expect "ToHaveTextAsync" → toHaveText; the expression when the title is not of that form.
    private static string AssertionName(string? title, string expression)
    {
        var match = title is null ? null : AssertionTitle().Match(title);
        if (match is not { Success: true })
        {
            return expression;
        }

        var name = match.Groups["name"].Value;
        if (name.EndsWith("Async", StringComparison.Ordinal))
        {
            name = name[..^"Async".Length];
        }

        return name.Length == 0 ? expression : char.ToLowerInvariant(name[0]) + name[1..];
    }

    // What a goto opens: the address, and that it had a query when it had one, so nobody takes the rest for all of it.
    private static string Open(string url)
    {
        var address = Address(url);
        return $"open {address}{(url.AsSpan(address.Length).StartsWith("?") ? QueryLeftOut : string.Empty)}";
    }

    // A URL without its query and fragment: a sign-in's codes and a mock scenario are no part of what is opened.
    private static string Address(string url)
    {
        var end = url.IndexOfAny(['?', '#']);
        return end < 0 ? url : url[..end];
    }

    private static bool IsSecretField(string? selector)
    {
        return selector is not null && selector.Contains("password", StringComparison.OrdinalIgnoreCase);
    }

    private static string Quote(string? text)
    {
        return $"\"{text}\"";
    }

    [GeneratedRegex("^Expect \"(?<name>[A-Za-z]+)\"$", RegexOptions.CultureInvariant)]
    private static partial Regex AssertionTitle();
}
