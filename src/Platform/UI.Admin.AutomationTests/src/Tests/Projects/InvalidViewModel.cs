using _42.Platform.UI.Admin.Automation.Pages;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Projects;

// The model of ProjectViewTests.Views_CreateInvalid_ShowsNameErrors in ProjectViewTests.json: the names that "New view"
// refuses, one against the pattern, a reserved one, and the name of a view that every project has.
public sealed record InvalidViewModel(string MalformedName, string ReservedName, string ExistingName)
{
    public string MalformedName { get; } = ModelValue.Require(
        MalformedName,
        !NameRules.MatchesPattern(MalformedName),
        "must not match the pattern of names, or the test creates it");

    public string ReservedName { get; } = ModelValue.Require(ReservedName, NameRules.IsReservedForProjectsAndViews(ReservedName), "must be a reserved name of projects and views, or the test creates it");

    public string ExistingName { get; } = ModelValue.Require(ExistingName, ExistingName == AppRoutes.DefaultView, "must be the view that every project has, or the test creates it");
}
