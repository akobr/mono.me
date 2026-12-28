namespace _42.Platform.UI.Admin.AutomationTests.Tests.Graph;

// The model of GraphFocusTests.GraphFocus_Filter_AddsMatchesAndKeepsWholeView in GraphFocusTests.json: the execution
// whose tree the graph draws, a responsibility without a link to the tree, and the text typed into "Filter annotations",
// which finds this responsibility only.
public sealed record GraphFilterModel(string Execution, string Unconnected, string Filter);
