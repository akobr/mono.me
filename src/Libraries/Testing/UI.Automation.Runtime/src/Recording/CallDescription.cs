namespace _42.Testing.UI.Automation.Runtime.Recording;

// A call of the trace as the timeline shows it. Kind: CallText.ActionKind or VerificationKind; Name: the action
// ("click", "fill", "goto") or the assertion ("toHaveText", "toBeVisible"); Target: SelectorText's description; Value:
// what an action typed or opened (redacted); Text: the whole sentence, e.g. click button "Create" or field "Keys" has
// the value "rst.x"; Expected and Negated: of a verification.
public sealed record CallDescription(string Kind, string Name, string Target, string? Value, string Text, string? Expected, bool? Negated);
