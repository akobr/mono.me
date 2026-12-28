namespace _42.Platform.UI.Admin.AutomationTests.Tests.Projects;

// The model of ProjectTests.Project_CreateInvalid_ShowsFieldErrors in ProjectTests.json: a valid new project, a name against
// the pattern, a reserved name, and the length of a generated description, one over the 500 characters the form takes. The
// project that exists already is the target's, not the model's.
public sealed record InvalidProjectModel(string Project, string MalformedName, string ReservedName, int DescriptionLength);
