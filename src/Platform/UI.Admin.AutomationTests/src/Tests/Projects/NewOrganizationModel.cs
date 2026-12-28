namespace _42.Platform.UI.Admin.AutomationTests.Tests.Projects;

// The model of OrganizationTests.Organization_Create_ListsItWithFirstProject in OrganizationTests.json: what the test fills
// into "New organization", the organization, its first project and that project's description.
public sealed record NewOrganizationModel(string Organization, string Project, string Description);
