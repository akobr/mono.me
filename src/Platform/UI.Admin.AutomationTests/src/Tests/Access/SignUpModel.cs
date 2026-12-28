namespace _42.Platform.UI.Admin.AutomationTests.Tests.Access;

// The model of the tests of SignInTests that sign a new user up and create an organization with its first project
// (SignInTests.json): Onboarding_JoinOnlyExhibition_CreatesOrganizationLater, Onboarding_WithoutSignUpAnswers_EndsNothing,
// Onboarding_PrivatePerson_AcceptsLicenseWithoutDataProcessing and Account_PrivatePerson_SwitchesToBusiness: the answer to
// "How do you sign up?" by its text, and the names of the organization and the project.
public sealed record SignUpModel(string SignUpAs, string Organization, string Project);
