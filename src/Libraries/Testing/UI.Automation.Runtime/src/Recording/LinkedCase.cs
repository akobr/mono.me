namespace _42.Testing.UI.Automation.Runtime.Recording;

// The case a link names, as the step source that has it answered: the source's system and the case, named by its own id
// (an alias of the link resolved to it, e.g. SCH-TYP-06 for 491).
public sealed record LinkedCase(string System, TestCaseDetails Details);
