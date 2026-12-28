namespace _42.Platform.UI.Admin.AutomationTests.Tests.Access;

// The model of SignInTests.Onboarding_Steps_MoveBackAndForthAndKeepInput in SignInTests.json: the name typed into
// "Organization" of the last step, which the form keeps over Back and Next and the test never submits.
public sealed record OnboardingDraftModel(string Organization);
