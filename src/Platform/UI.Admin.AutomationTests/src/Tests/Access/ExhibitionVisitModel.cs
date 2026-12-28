namespace _42.Platform.UI.Admin.AutomationTests.Tests.Access;

// The model of SignInTests.Onboarding_JoinExhibitionWithOrganization_OpensItAsReader in SignInTests.json: the answer to
// "How do you sign up?" by its text, the user's own organization with its first project, and the subject of the
// exhibition's catalog in the mock that the new Reader looks up.
public sealed record ExhibitionVisitModel(string SignUpAs, string Organization, string Project, string Subject);
