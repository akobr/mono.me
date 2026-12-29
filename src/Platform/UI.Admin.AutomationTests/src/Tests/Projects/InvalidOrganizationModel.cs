using _42.Platform.UI.Admin.Automation.Pages;

namespace _42.Platform.UI.Admin.AutomationTests.Tests.Projects;

// The model of OrganizationTests.Organization_CreateInvalid_ShowsFieldErrors in OrganizationTests.json: a valid new
// organization and first project, which fill the fields that are not under test; a name against the pattern, a reserved
// organization name and a reserved project name; and the length of a generated description, one over the 500 characters the
// form takes. The organization and the project that exist already are the target's, not the model's.
public sealed record InvalidOrganizationModel(
    string Organization,
    string Project,
    string MalformedName,
    string ReservedOrganization,
    string ReservedProject,
    int DescriptionLength)
{
    public string MalformedName { get; } = ModelValue.Require(
        MalformedName,
        !NameRules.MatchesPattern(MalformedName),
        "must not match the pattern of names, or the test creates it");

    public string ReservedProject { get; } = ModelValue.Require(ReservedProject, NameRules.IsReservedForProjectsAndViews(ReservedProject), "must be a reserved name of projects and views, or the test creates it");

    public int DescriptionLength { get; } = ModelValue.Require(
        DescriptionLength,
        DescriptionLength == 501,
        "must be 501, one over the limit of 500, or the test creates the project");
}
