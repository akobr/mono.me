namespace _42.Platform.UI.Admin.AutomationTests.Tests.Annotations;

// The model of AnnotationDetailTests.AnnotationDetail_Lineage_LinksAncestorsAndDescendants in AnnotationDetailTests.json:
// the unit of execution uxe.<s>.<r>.<c1>.<u>, whose creation creates its ancestors, and the other executions of its
// subject and responsibility, one per context <c2>, <c3>, …. The Execution group of the subject previews 5 executions, so
// "Show all" needs at least 5 of them beside the unit of execution's own.
public sealed record AnnotationLineageModel(string UnitOfExecution, string[] Executions)
{
    public string[] Executions { get; } = ModelValue.Require(
        Executions,
        Executions.Length >= 5,
        "must be at least 5, because the group shows 5 before \"Show all\"");
}
