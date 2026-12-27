// In the root namespace like the attributes that add these categories.
namespace _42.Platform.UI.Admin.AutomationTests;

// The Platform's TUnit categories next to the library's Elementary, Serial and Area-<area>; a run selects or leaves
// them out with --treenode-filter "/**[Category!=DisposableProject]".
public static class PlatformCategories
{
    // [DesktopOnly]: skipped below App.DockedSidebarWidth (1024 px).
    public const string DesktopOnly = "DesktopOnly";

    // [PhoneOnly]: skipped at App.PhoneWidth (640 px) and wider.
    public const string PhoneOnly = "PhoneOnly";

    // [DisposableProject]: creates a project in the target's organization (PlatformTest.CreateDisposableProjectAsync), or
    // an organization of its own (PlatformTest.CreateDisposableOrganizationAsync), and deletes it when it ends.
    public const string DisposableProject = "DisposableProject";

    // [CertificateKinds]: needs the credential kind Certificate or CertificateAndApiKey, which a deployment may turn off
    // (MachineAuth:DisabledCredentialKinds).
    public const string CertificateKinds = "CertificateKinds";

    // The narration checks (Narration/NarrationTests.cs): plain tests that need no target.
    public const string Narration = "Narration";

    // The checks of the test code itself (Checks/), such as the regex options Playwright takes: plain tests that need no
    // target.
    public const string Checks = "Checks";

    // The checks of the page objects against a stand-in page in Playwright's Chromium (Checks/OneTimeSecretDialogTests and
    // Checks/FeatureLimitsTests): no target, but a browser, so they are no Checks.
    public const string ChromiumChecks = "ChromiumChecks";
}
