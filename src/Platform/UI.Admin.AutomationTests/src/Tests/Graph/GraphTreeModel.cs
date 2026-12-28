namespace _42.Platform.UI.Admin.AutomationTests.Tests.Graph;

// The model of the graph tests that draw the tree of one execution (GraphFocusTests, GraphLegendTests, GraphMemoryTests,
// GraphNodeDetailTests, GraphOverviewTests and GraphToolbarTests, each in its <Class>.json): the execution
// exe.<s>.<r>.<c>, whose Bulk create also creates its four ancestors (GraphTree).
public sealed record GraphTreeModel(string Execution);
