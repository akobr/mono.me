namespace _42.Platform.UI.Admin.AutomationTests.Tests.Access;

// The model of MemberTests.Members_ChangeRoleAndRemove_UpdatesTable in MemberTests.json: a project of the mock's data as
// "<organization>/<project>", its member whose role the test changes, with the new role by its raw name, and its member the
// test removes.
public sealed record MemberChangesModel(string Project, string Member, string Role, string Removed);
