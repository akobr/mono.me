using TUnit.Core;

// In the root namespace like AreaAttribute, so a test writes [DisposableProject] without a using.
namespace _42.Platform.Cli.AutomationTests;

// A test that changes project-wide state in a project of its own (mode P, CliTest.CreateDisposableProjectAsync, as an
// Owner of Target:Organization through sform account points create in a pseudo terminal), or deletes an organization of
// its own (CliTest.CreateDisposableOrganizationAsync): the category DisposableProject. The test deletes the project or
// the organization and asks for its purge when it ends; one that a cleanup cannot delete (the API asks for a recent
// sign-in) is left to the maintenance purge (Maintenance/DisposableTargetMaintenance). A run can leave these tests out
// with --treenode-filter "/**[Category!=DisposableProject]".
public sealed class DisposableProjectAttribute() : CategoryAttribute(CliCategories.DisposableProject);
