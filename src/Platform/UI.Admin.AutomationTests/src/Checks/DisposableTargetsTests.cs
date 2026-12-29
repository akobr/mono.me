using _42.Platform.UI.Admin.Automation.Data;
using _42.Platform.UI.Admin.Automation.Support;
using _42.Testing.UI.Automation.Runtime.Data;
using _42.Testing.UI.Automation.Runtime.TUnit;

namespace _42.Platform.UI.Admin.AutomationTests.Checks;

// Which projects and organizations the cleanup of a test may delete (DisposableTargets.ThrowIfNotOfRun): the ones that
// its run generated, never a name that someone wrote into a JSON model. Plain TUnit tests, no target.
[Category(PlatformCategories.Checks)]
[Unreported]
public sealed class DisposableTargetsTests
{
    private const string RunId = "20261231-142233-k3x9";
    private const string RunSlug = $"at-{RunId}";

    [Test]
    public async Task TheNamesThatTheRunGenerates_MayBeDeleted()
    {
        var data = new PlatformData(new SeededData(7, nameof(DisposableTargetsTests)), RunId);

        await Assert.That(data.RunSlug).IsEqualTo(RunSlug);
        await Assert.That(() => DisposableTargets.ThrowIfNotOfRun($"acme.{data.ProjectKey()}", data.RunSlug)).ThrowsNothing();
        await Assert.That(() => DisposableTargets.ThrowIfNotOfRun(data.OrganizationKey(), data.RunSlug)).ThrowsNothing();
    }

    [Test]
    [Arguments("acme.billing")] // a fixed project
    [Arguments("exhibition")] // a fixed organization
    [Arguments("acme.<disposable-project>")] // a placeholder that the test did not set
    [Arguments("acme.at-20261230-080000-a1b2-prj-1f2e-dolor-amet")] // a project of another run
    [Arguments("at-20261231-142233-k3x9-org-1f2e-dolor-amet.billing")] // a fixed project of the run's organization
    [Arguments("acme.at-20261231-142233-k3x9")] // the slug alone
    [Arguments("acme.")]
    public async Task AnyOtherName_IsRefused(string key)
    {
        await Assert.That(() => DisposableTargets.ThrowIfNotOfRun(key, RunSlug))
            .Throws<ArgumentException>()
            .WithMessageContaining($"'{key}' is no project or organization of this run ({RunSlug}-…)");
    }
}
