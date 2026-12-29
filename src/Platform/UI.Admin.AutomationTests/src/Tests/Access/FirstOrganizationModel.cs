namespace _42.Platform.UI.Admin.AutomationTests.Tests.Access;

// The model of SignInTests.Onboarding_NewUser_CreatesFirstOrganization in SignInTests.json: the answer to "How do you
// sign up?" by its text, a reserved name, which the form refuses as an organization, and the organization, its first
// project and the project's description, with spaces around it that the product drops.
public sealed record FirstOrganizationModel(string SignUpAs, string ReservedOrganization, string Organization, string Project, string Description)
{
    public string Description { get; } = ModelValue.Require(
        Description,
        Description != Description.Trim(),
        "must have spaces around it, which the product drops");
}
