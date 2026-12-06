using TUnit.Core;

// In the root namespace like AreaAttribute, so a test writes [DisposableProject] without a using.
namespace _42.Platform.UI.Admin.AutomationTests;

// A test that changes project-wide state in a project of its own (PlatformTest.CreateDisposableProjectAsync, as an
// Owner of Target:Organization), or deletes an organization of its own (PlatformTest.CreateDisposableOrganizationAsync):
// the category DisposableProject. On a deployed target the test deletes the project or the organization and asks for
// its purge when it ends; one that the API's step-up keeps (a sign-in older than its window) is left to the maintenance
// purge (AutomationDataTests.PurgeDisposableTargets). A run can leave these tests out with
// --treenode-filter "/**[Category!=DisposableProject]".
public sealed class DisposableProjectAttribute() : CategoryAttribute(PlatformCategories.DisposableProject);
