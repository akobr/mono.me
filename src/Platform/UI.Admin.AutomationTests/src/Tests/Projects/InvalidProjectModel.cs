using _42.Platform.UI.Admin.Automation.Pages;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Projects;

// The model of ProjectTests.Project_CreateInvalid_ShowsFieldErrors in ProjectTests.json: a valid new project, a name against
// the pattern, a reserved name, and the length of a generated description, one over the 500 characters the form takes. The
// project that exists already is the target's, not the model's.
public sealed record InvalidProjectModel(string Project, string MalformedName, string ReservedName, int DescriptionLength)
{
    public string MalformedName { get; } = ModelValue.Require(
        MalformedName,
        !NameRules.MatchesPattern(MalformedName),
        "must not match the pattern of names, or the test creates it");

    public string ReservedName { get; } = ModelValue.Require(ReservedName, NameRules.IsReservedForProjectsAndViews(ReservedName), "must be a reserved name of projects and views, or the test creates it");

    public int DescriptionLength { get; } = ModelValue.Require(
        DescriptionLength,
        DescriptionLength == 501,
        "must be 501, one over the limit of 500, or the test creates the project");
}
