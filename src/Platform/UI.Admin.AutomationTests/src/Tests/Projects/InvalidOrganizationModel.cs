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
    int DescriptionLength);
