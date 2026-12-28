namespace _42.Platform.UI.Admin.AutomationTests.Tests.Projects;

// The model of ProjectViewTests.Views_CreateInvalid_ShowsNameErrors in ProjectViewTests.json: the names that "New view"
// refuses, one against the pattern, a reserved one, and the name of a view that every project has.
public sealed record InvalidViewModel(string MalformedName, string ReservedName, string ExistingName);
