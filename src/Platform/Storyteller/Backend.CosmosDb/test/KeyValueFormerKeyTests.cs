#nullable enable

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Deleting;
using _42.Platform.Storyteller.Features;
using _42.Platform.Storyteller.KeyValues;
using _42.Platform.Storyteller.KeyValues.Policy;
using _42.Platform.Storyteller.KeyValues.Protection;
using Azure;
using Azure.Identity;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace _42.Platform.Storyteller.Backend.CosmosDb.UnitTests;

// The HSM level got key names of its own (424-597): the hourly maintenance moves a project that used the level before to
// the new key, with every stored version, and a key that fails doesn't stop the checks of the project's other keys. The
// providers are the class's own, in a vault of their own, because the suite shares its fakes and its projects.
public sealed class KeyValueFormerKeyTests : BaseTestsClass, IDisposable
{
    private const string Org = TestConstants.Organization;
    private const string View = Constants.DefaultViewName;
    private const string NewName = "hsm-own";

    private static readonly KeyValueCaller Admin = KeyValueCaller.WithSecrets(AuditActor.Account("admin"));
    private static readonly KeyValueReadOptions Reveal = new() { Reveal = true, IncludeDeleted = true };
    private static readonly KeyValueProtection[] WithHsm = [KeyValueProtection.Public, KeyValueProtection.Standard, KeyValueProtection.Hsm];

    private readonly FakeKeyEncryptionProvider _standard = new(KeyValueProtection.Standard, "former.vault.local");
    private readonly FakeKeyEncryptionProvider _hsm = new(KeyValueProtection.Hsm, "former.vault.local");
    private readonly FakeCustomerKeyProvider _customer = new();
    private readonly SwitchableAvailability _availability = new();
    private readonly SwitchableDeletionState _deletion = new();
    private readonly RecordingLogger _logger = new();
    private readonly EnvelopeValueProtector _protector;
    private readonly CosmosKeyValueMaintenanceService _maintenance;
    private readonly CosmosKeyValueService _keyValues;
    private readonly CosmosKeyValuePolicyService _policies;

    public KeyValueFormerKeyTests(Startup startup)
        : base(startup)
    {
        var services = Context.Services;
        IKeyEncryptionProvider[] providers = [_standard, _hsm, _customer];
        _protector = ActivatorUtilities.CreateInstance<EnvelopeValueProtector>(services, providers, _availability);
        _maintenance = ActivatorUtilities.CreateInstance<CosmosKeyValueMaintenanceService>(services, providers, _availability, _deletion, _logger);
        _keyValues = ActivatorUtilities.CreateInstance<CosmosKeyValueService>(services, _availability, _protector, _maintenance);
        _policies = ActivatorUtilities.CreateInstance<CosmosKeyValuePolicyService>(services, providers, _availability);
    }

    private IKeyValuePolicyStore Store => Context.Services.GetRequiredService<IKeyValuePolicyStore>();

    public void Dispose() => _protector.Dispose();

    [Fact]
    public async Task AFormerKey_IsReplacedAtTheNextRun_WithEveryStoredVersion()
    {
        var project = await CreateProjectAsync("moves");
        await SetAsync(project, "a", "a1");
        await SetAsync(project, "a", "a2");
        await SetAsync(project, "b", "b1");
        await SetAsync(project, "b", "b2");
        await _keyValues.DeleteAsync(Org, project, View, "b", new KeyValueDeleteOptions(), Admin);
        await SetAsync(project, "c", "c1", "rollout");
        await _keyValues.SetAsync(Org, project, View, "s", new KeyValueWrite { Protection = KeyValueProtection.Standard, Value = "standard" }, Admin);
        var before = await Store.GetCurrentAsync(Org, project);
        var deletedBefore = await _keyValues.GetAsync(Org, project, View, "b", new KeyValueReadOptions { IncludeDeleted = true }, Admin);

        _hsm.UseKeyName(NewName);
        await RunAsync(project);

        // at once, without waiting for the 20 hours since the last check
        var moved = await Store.GetCurrentAsync(Org, project);
        moved.Hsm!.Key!.KeyId.Should().Be(_hsm.KeyId).And.EndWith($"/{NewName}");
        moved.Hsm.Key.CurrentKeyVersion.Should().Be(_hsm.CurrentVersion);
        moved.Hsm.Backend.Should().Be(before.Hsm!.Backend);
        moved.Standard.Should().BeEquivalentTo(before.Standard, "only the former key brought the check forward");
        moved.Rewrap!.Protection.Should().Be(KeyValueProtection.Hsm);
        moved.Rewrap.CompletedAt.Should().NotBeNull();
        moved.Rewrap.Remaining.Should().Be(0);
        moved.Rewrap.Processed.Should().Be(6, "a (catalog and 1 history item), b (deleted catalog and 2 history items) and c in the other view");
        (await CountFormerAsync(project)).Should().Be(0);

        (await _keyValues.GetAsync(Org, project, View, "a", Reveal, Admin))!.Value.Should().Be("a2");
        (await _keyValues.GetVersionAsync(Org, project, View, "a", 1, reveal: true, Admin))!.Value.Should().Be("a1");
        (await _keyValues.GetAsync(Org, project, "rollout", "c", Reveal, Admin))!.Value.Should().Be("c1");
        (await _keyValues.GetAsync(Org, project, View, "s", Reveal, Admin))!.Value.Should().Be("standard");
        var deletedAfter = await _keyValues.GetAsync(Org, project, View, "b", Reveal, Admin);
        deletedAfter!.Value.Should().Be("b2");
        deletedAfter.ExpiresAt.Should().BeCloseTo(deletedBefore!.ExpiresAt!.Value, TimeSpan.FromSeconds(5), "the re-wrap keeps the ttl");

        // and nothing is left for the next run
        await RunAsync(project);
        (await Store.GetCurrentAsync(Org, project)).Version.Should().Be(moved.Version);
        _logger.Errors.Should().BeEmpty();
        _logger.Warnings.Should().Equal(
            $"The former Hsm key of {Org}.{project} is being replaced: a re-wrap moves the stored versions from {before.Hsm.Key!.KeyId} to {_hsm.KeyId}");
    }

    [Fact]
    public async Task AFormerKey_IsLeftAlone_WhileTheDeploymentTurnedTheLevelOff()
    {
        var project = await CreateProjectAsync("off");
        await SetAsync(project, "a", "a1");
        await RunAsync(project); // records the Standard key, which a run does at once
        var before = await Store.GetCurrentAsync(Org, project);
        _hsm.UseKeyName(NewName);
        _availability.TurnOff(KeyValueProtection.Hsm);
        var calls = _hsm.KeyCallCount;

        await RunAsync(project);

        _hsm.KeyCallCount.Should().Be(calls);
        (await Store.GetCurrentAsync(Org, project)).Version.Should().Be(before.Version);

        _availability.TurnOff();
        await RunAsync(project);
        (await CountFormerAsync(project)).Should().Be(0);
    }

    [Fact]
    public async Task AFormerKey_OfADeletedProject_GetsNoReplacement()
    {
        var project = await CreateProjectAsync("deleted");
        await SetAsync(project, "a", "a1");
        await RunAsync(project); // records the Standard key, which a run does at once
        var before = await Store.GetCurrentAsync(Org, project);
        _hsm.UseKeyName(NewName);
        _deletion.IsDeleted = true;
        var calls = _hsm.KeyCallCount;

        await RunAsync(project);

        _hsm.KeyCallCount.Should().Be(calls, "no key is created for a deleted target");
        (await Store.GetCurrentAsync(Org, project)).Version.Should().Be(before.Version);
        _logger.Errors.Should().BeEmpty("a deletion is no failure");
    }

    // A project has one re-wrap at a time. The key of the new name may not exist yet, so it isn't even read.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFormerKey_WaitsForTheOpenReWrapOfAnotherLevel(bool startsInTheSameCheck)
    {
        var project = await CreateProjectAsync("waits");
        await SetAsync(project, "a", "a1");
        await _keyValues.SetAsync(Org, project, View, "s", new KeyValueWrite { Protection = KeyValueProtection.Standard, Value = "standard" }, Admin);

        if (startsInTheSameCheck)
        {
            // the vault rotated by itself: the check of the Standard key starts its re-wrap, right before the HSM key's turn
            await _standard.RotateAsync(await Store.GetScopeAsync(Org, project), new KeyValuePolicy());
        }
        else
        {
            await _policies.RotateAsync(Org, project, KeyValueProtection.Standard, Admin);
        }

        _hsm.UseKeyName(NewName);
        var calls = _hsm.KeyCallCount;

        var waiting = await _maintenance.CheckKeysAsync(Org, project, force: true);

        _hsm.KeyCallCount.Should().Be(calls);
        waiting.Hsm!.Key!.KeyId.Should().NotBe(_hsm.KeyId);
        waiting.Rewrap!.Protection.Should().Be(KeyValueProtection.Standard);
        waiting.Rewrap.CompletedAt.Should().BeNull();
        _logger.Warnings.Should().Equal($"The former Hsm key of {Org}.{project} is not replaced yet: it waits for the open re-wrap of the Standard level");

        await RunAsync(project);
        var completed = await Store.GetCurrentAsync(Org, project);
        completed.Rewrap!.Protection.Should().Be(KeyValueProtection.Standard);
        completed.Rewrap.CompletedAt.Should().NotBeNull("the waiting key doesn't stop it");
        (await CountFormerAsync(project)).Should().Be(1);

        await RunAsync(project);
        (await CountFormerAsync(project)).Should().Be(0);
        _logger.Errors.Should().BeEmpty();
    }

    // A rotation of the former key whose re-wrap was still open when the API got the new names.
    [Fact]
    public async Task AFormerKey_WithAnOpenReWrapOfItsOwnLevel_IsReplacedAndTheReWrapCompletes()
    {
        var project = await CreateProjectAsync("own");
        await SetAsync(project, "a", "a1");
        await _policies.RotateAsync(Org, project, KeyValueProtection.Hsm, Admin);
        _hsm.UseKeyName(NewName);

        await RunAsync(project);

        var moved = await Store.GetCurrentAsync(Org, project);
        moved.Hsm!.Key!.KeyId.Should().Be(_hsm.KeyId);
        moved.Rewrap!.TargetKeyVersion.Should().Be(_hsm.CurrentVersion);
        moved.Rewrap.CompletedAt.Should().NotBeNull();
        (await CountFormerAsync(project)).Should().Be(0);
    }

    // The history keeps the level of a secret for up to 365 days after the project stopped to allow it.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AProjectThatNoLongerAllowsTheLevel_IsMovedToo_AlsoOnceItAllowsItAgain(bool allowsItAgain)
    {
        var project = await CreateProjectAsync("history");
        await SetAsync(project, "a", "a1");
        await _keyValues.SetAsync(Org, project, View, "a", new KeyValueWrite { Protection = KeyValueProtection.Standard, Value = "a2" }, Admin);
        await AllowAsync(project, KeyValueProtection.Public, KeyValueProtection.Standard);
        _hsm.UseKeyName(NewName);

        if (allowsItAgain)
        {
            var allowed = await AllowAsync(project, WithHsm);
            allowed.Hsm!.Key!.KeyId.Should().NotBe(_hsm.KeyId, "the former key stays recorded until its secrets are moved");
        }

        (await CountFormerAsync(project)).Should().Be(1);
        await RunAsync(project);

        var moved = await Store.GetCurrentAsync(Org, project);
        moved.Hsm!.Key!.KeyId.Should().Be(_hsm.KeyId);
        moved.AllowedProtections.Contains(KeyValueProtection.Hsm).Should().Be(allowsItAgain);
        (await CountFormerAsync(project)).Should().Be(0);
        (await _keyValues.GetVersionAsync(Org, project, View, "a", 1, reveal: true, Admin))!.Value.Should().Be("a1");
    }

    [Fact]
    public async Task AProjectThatNeverUsedTheLevel_GetsNoKey_AndAFirstUseRecordsTheNewOne()
    {
        var project = await Context.CreateProjectWithAccessPointAsync("former-never");
        await _keyValues.SetAsync(Org, project, View, "s", new KeyValueWrite { Protection = KeyValueProtection.Standard, Value = "standard" }, Admin);
        _hsm.UseKeyName(NewName);

        await RunAsync(project);
        _hsm.KeyCallCount.Should().Be(0);

        var allowed = await AllowAsync(project, WithHsm);
        allowed.Hsm!.Key!.KeyId.Should().Be(_hsm.KeyId);
        allowed.Rewrap.Should().BeNull();
    }

    // The stored versions move with the next hourly run, as after every rotation.
    [Fact]
    public async Task ARotation_RecordsTheNewKeyAtOnce_AndTheNextRunMovesTheVersions()
    {
        var project = await CreateProjectAsync("rotated");
        await SetAsync(project, "a", "a1");
        _hsm.UseKeyName(NewName);

        var rotated = await _policies.RotateAsync(Org, project, KeyValueProtection.Hsm, Admin);
        rotated.Hsm!.Key!.KeyId.Should().Be(_hsm.KeyId);
        (await CountFormerAsync(project)).Should().Be(1);

        await RunAsync(project);
        (await CountFormerAsync(project)).Should().Be(0);
    }

    [Fact]
    public async Task APairThatIsPurgedDuringTheReWrap_DoesNotKeepItOpen()
    {
        var project = await CreateProjectAsync("gone");
        await SetAsync(project, "a", "a1");
        _hsm.UseKeyName(NewName);
        _hsm.BeforeUnwrap = async () =>
        {
            _hsm.BeforeUnwrap = null;
            await _keyValues.DeleteAsync(Org, project, View, "a", new KeyValueDeleteOptions { Permanent = true }, Admin);
        };

        await RunAsync(project);

        var done = (await Store.GetCurrentAsync(Org, project)).Rewrap!;
        done.CompletedAt.Should().NotBeNull();
        done.Remaining.Should().Be(0);
        done.Processed.Should().Be(0);
    }

    // The run works on a copy of the policy. What an Administrator saves meanwhile stays, except the key that the run moved.
    [Fact]
    public async Task SettingsThatAnAdministratorSavesDuringTheRun_AreKept()
    {
        var project = await CreateProjectAsync("settings");
        await SetAsync(project, "a", "a1");
        await SetCustomerKeyAsync(project, "https://customer.vault.azure.net/keys/first");
        _hsm.UseKeyName(NewName);
        _hsm.AfterEnsure = async () =>
        {
            _hsm.AfterEnsure = null;
            await SetCustomerKeyAsync(project, "https://customer.vault.azure.net/keys/second");
            await _policies.UpdateAsync(Org, project, new KeyValuePolicyUpdate { HsmRotationInterval = TimeSpan.FromDays(90) }, Admin);
        };

        var saved = await _maintenance.CheckKeysAsync(Org, project, force: true);

        saved.Hsm!.Key!.KeyId.Should().Be(_hsm.KeyId);
        saved.Hsm.RotationInterval.Should().Be(TimeSpan.FromDays(90));
        saved.Byok!.KeyUri.Should().Be("https://customer.vault.azure.net/keys/second");
        saved.Byok.Health.Should().Be(CustomerKeyHealth.Unknown, "the check was of the first key");
        saved.Rewrap!.Protection.Should().Be(KeyValueProtection.Hsm);
    }

    [Fact]
    public async Task TheCheckOfTheCustomersKey_IsKept_WhenAnAdministratorSavesOtherSettingsDuringTheRun()
    {
        var project = await CreateProjectAsync("checked");
        await SetCustomerKeyAsync(project, "https://customer.vault.azure.net/keys/good-kek");
        _hsm.UseKeyName(NewName);
        _hsm.AfterEnsure = async () =>
        {
            _hsm.AfterEnsure = null;
            await _policies.UpdateAsync(Org, project, new KeyValuePolicyUpdate { HsmRotationInterval = TimeSpan.FromDays(90) }, Admin);
        };

        var saved = await _maintenance.CheckKeysAsync(Org, project, force: true);

        saved.Byok!.Health.Should().Be(CustomerKeyHealth.Healthy);
        saved.Byok.LastCheckedAt.Should().NotBeNull();
        saved.Hsm!.RotationInterval.Should().Be(TimeSpan.FromDays(90));
    }

    // The former content of a pair that is written during the re-wrap goes to the history with its former envelope.
    [Fact]
    public async Task APairThatChangesDuringTheReWrap_KeepsItOpen_AndTheNextRunMovesItsFormerVersion()
    {
        var project = await CreateProjectAsync("changes");
        await SetAsync(project, "a", "a1");
        _hsm.UseKeyName(NewName);
        _hsm.BeforeUnwrap = async () =>
        {
            _hsm.BeforeUnwrap = null;
            await SetAsync(project, "a", "a2");
        };

        await RunAsync(project);

        var open = (await Store.GetCurrentAsync(Org, project)).Rewrap!;
        open.CompletedAt.Should().BeNull();
        open.Remaining.Should().Be(1);
        open.LastError.Should().BeNull("a change is no error");
        (await CountFormerAsync(project)).Should().Be(1, "version 1 is in the history now, still under the former key");

        await RunAsync(project);

        var done = (await Store.GetCurrentAsync(Org, project)).Rewrap!;
        done.CompletedAt.Should().NotBeNull();
        done.Remaining.Should().Be(0);
        (await CountFormerAsync(project)).Should().Be(0);
        (await _keyValues.GetVersionAsync(Org, project, View, "a", 1, reveal: true, Admin))!.Value.Should().Be("a1");
        (await _keyValues.GetAsync(Org, project, View, "a", Reveal, Admin))!.Value.Should().Be("a2");
    }

    [Fact]
    public async Task AReplacementThatFails_IsTriedAtEveryRun_AndSavesNothing()
    {
        var project = await CreateProjectAsync("refused");
        await SetAsync(project, "a", "a1");
        await RunAsync(project); // records the Standard key, which a run does at once
        var before = await Store.GetCurrentAsync(Org, project);
        _hsm.UseKeyName(NewName);
        _hsm.EnsureFailure = KeyValueErrors.KeyNotHardwareProtected();

        await RunAsync(project);
        await RunAsync(project);

        (await Store.GetCurrentAsync(Org, project)).Version.Should().Be(before.Version, "a policy that grows every hour refuses the changes of its Administrators");
        _logger.Errors.Should().HaveCount(2).And.OnlyContain(message => message == $"The key/value maintenance of {Org}.{project} failed for the Hsm key");
        (await _keyValues.GetAsync(Org, project, View, "a", Reveal, Admin))!.Value.Should().Be("a1", "the former key still opens it");

        _hsm.EnsureFailure = null;
        await RunAsync(project);
        (await CountFormerAsync(project)).Should().Be(0);
    }

    public static TheoryData<Exception> Failures() => new()
    {
        new RequestFailedException(403, "The user, group or application does not have keys get permission."),
        new TaskCanceledException("The vault did not answer in time."),
        new AggregateException("Retry failed after 4 tries. (No such host is known.)"),
        new AuthenticationFailedException("The managed identity did not answer."),
        KeyValueErrors.KeyNotHardwareProtected(),
    };

    // Before, the exception of one key ended the check of the whole project, and its open re-wrap waited with it.
    [Theory]
    [MemberData(nameof(Failures), DisableDiscoveryEnumeration = true)]
    public async Task AKeyThatFails_DoesNotStopTheChecksOfTheOthers(Exception failure)
    {
        var project = await CreateProjectAsync("fails");
        await SetAsync(project, "a", "a1");
        await _keyValues.SetAsync(Org, project, View, "s", new KeyValueWrite { Protection = KeyValueProtection.Standard, Value = "standard" }, Admin);
        var before = await Store.GetCurrentAsync(Org, project);
        await _standard.RotateAsync(await Store.GetScopeAsync(Org, project), before);
        await SetCustomerKeyAsync(project, "https://customer.vault.azure.net/keys/good-kek");
        _hsm.KeyInfoFailure = failure;

        var checkedPolicy = await _maintenance.CheckKeysAsync(Org, project, force: true);

        checkedPolicy.Standard!.CurrentKeyVersion.Should().Be(_standard.CurrentVersion);
        checkedPolicy.Rewrap!.Protection.Should().Be(KeyValueProtection.Standard);
        checkedPolicy.Hsm!.Key.Should().BeEquivalentTo(before.Hsm!.Key, "a key that failed keeps its record");
        checkedPolicy.Byok!.Health.Should().Be(CustomerKeyHealth.Healthy);
        _logger.Errors.Should().Equal($"The key/value maintenance of {Org}.{project} failed for the Hsm key");

        await RunAsync(project);
        (await Store.GetCurrentAsync(Org, project)).Rewrap!.CompletedAt.Should().NotBeNull();
    }

    [Theory]
    [MemberData(nameof(Failures), DisableDiscoveryEnumeration = true)]
    public async Task AStandardKeyThatFails_DoesNotStopTheMoveOfAFormerHsmKey(Exception failure)
    {
        var project = await CreateProjectAsync("standard");
        await SetAsync(project, "a", "a1");
        _standard.EnsureFailure = failure; // the policy doesn't know the Standard key yet
        _hsm.UseKeyName(NewName);

        await RunAsync(project);

        var moved = await Store.GetCurrentAsync(Org, project);
        moved.Standard.Should().BeNull();
        moved.Hsm!.Key!.KeyId.Should().Be(_hsm.KeyId);
        (await CountFormerAsync(project)).Should().Be(0);
        _logger.Errors.Should().Equal($"The key/value maintenance of {Org}.{project} failed for the Standard key");
    }

    // The provider translates the answers of the customer's vault, but not every failure of the SDK: a vault name that
    // doesn't resolve is an AggregateException. It once ended the check before anything was saved.
    [Theory]
    [MemberData(nameof(Failures), DisableDiscoveryEnumeration = true)]
    public async Task ACustomersKeyThatFails_IsRecorded_AndDoesNotStopTheMoveOfAFormerHsmKey(Exception failure)
    {
        var project = await CreateProjectAsync("customer");
        await SetAsync(project, "a", "a1");
        await SetCustomerKeyAsync(project, "https://typo.vault.azure.net/keys/good-kek");
        _customer.KeyInfoFailure = failure;
        _hsm.UseKeyName(NewName);

        var checkedPolicy = await _maintenance.CheckKeysAsync(Org, project, force: true);

        checkedPolicy.Hsm!.Key!.KeyId.Should().Be(_hsm.KeyId);
        checkedPolicy.Byok!.Health.Should().Be(CustomerKeyHealth.Unavailable);
        checkedPolicy.Byok.LastCheckedAt.Should().NotBeNull();
        checkedPolicy.Byok.LastError.Should().Be(failure is StorytellerException ? failure.Message : "The customer's key is not available: the vault did not answer as expected");

        await RunAsync(project);
        (await CountFormerAsync(project)).Should().Be(0);
        _logger.Errors.Should().BeEmpty();
    }

    // A failure of the vault while the versions are moved stays with the project: the run goes on with the next one, and the
    // Administrators read an error without the names of the deployment.
    [Theory]
    [MemberData(nameof(Failures), DisableDiscoveryEnumeration = true)]
    public async Task AVersionThatFails_KeepsTheReWrapOpen_AndTheRunGoesOn(Exception failure)
    {
        var project = await CreateProjectAsync("version");
        await SetAsync(project, "a", "a1");
        await SetAsync(project, "b", "b1");
        _hsm.UseKeyName(NewName);
        _hsm.BeforeUnwrap = () =>
        {
            _hsm.BeforeUnwrap = null;
            throw failure;
        };

        await RunAsync(project);

        var open = (await Store.GetCurrentAsync(Org, project)).Rewrap!;
        open.CompletedAt.Should().BeNull();
        open.Remaining.Should().Be(-1);
        open.Processed.Should().Be(1);
        open.LastError.Should().Be(failure is StorytellerException ? failure.Message : "The Hsm key could not be used for a stored version.");

        // error reporting takes errors only, and the refusals of the platform itself are no failure to look into
        string[] errors = failure is StorytellerException ? [] : [UnexpectedFailureOf(project)];
        _logger.Errors.Should().Equal(errors);

        await RunAsync(project);
        (await Store.GetCurrentAsync(Org, project)).Rewrap!.CompletedAt.Should().NotBeNull();
        (await CountFormerAsync(project)).Should().Be(0);
        _logger.Errors.Should().Equal(errors);
    }

    // A vault that refuses a project refuses all its versions, and a defect meets every one of them: one error for the run.
    [Fact]
    public async Task VersionsThatAllFail_LogOneErrorPerRun()
    {
        var project = await CreateProjectAsync("defect");
        await SetAsync(project, "a", "a1");
        await SetAsync(project, "b", "b1");
        await SetAsync(project, "c", "c1");
        _hsm.UseKeyName(NewName);
        _hsm.BeforeUnwrap = () => throw new InvalidOperationException("A defect.");

        await RunAsync(project);

        _logger.Errors.Should().Equal(UnexpectedFailureOf(project));
        _logger.Warnings.Where(message => message.StartsWith("Could not re-wrap ", StringComparison.Ordinal)).Should().HaveCount(3);

        await RunAsync(project);

        _logger.Errors.Should().Equal(UnexpectedFailureOf(project), UnexpectedFailureOf(project));
        (await Store.GetCurrentAsync(Org, project)).Rewrap!.CompletedAt.Should().BeNull();
    }

    // A timeout can look like the end of the run, which it is not: only the run's own token ends it.
    [Fact]
    public async Task AProjectWhoseReWrapTimesOut_IsLogged_AndDoesNotEndTheRun()
    {
        var project = await CreateProjectAsync("timeout");
        await SetAsync(project, "a", "a1");
        await _policies.RotateAsync(Org, project, KeyValueProtection.Hsm, Admin);
        _hsm.KeyInfoFailure = new TaskCanceledException("The vault did not answer in time.");

        await RunAsync(project);

        _logger.Errors.Should().Contain($"The key/value maintenance of {Org}.{project} failed");
    }

    // The Standard key that the policy doesn't know yet is tried at every run too (424-167).
    [Fact]
    public async Task AMissingStandardKeyThatFails_SavesNothing_AndTheHsmKeyWaitsForItsInterval()
    {
        var project = await CreateProjectAsync("missing");
        var before = await Store.GetCurrentAsync(Org, project);
        before.Standard.Should().BeNull();
        _standard.EnsureFailure = new RequestFailedException(403, "refused");
        var calls = _hsm.KeyCallCount;

        await RunAsync(project);
        await RunAsync(project);

        (await Store.GetCurrentAsync(Org, project)).Version.Should().Be(before.Version);
        _hsm.KeyCallCount.Should().Be(calls);

        _standard.EnsureFailure = null;
        await RunAsync(project);
        (await Store.GetCurrentAsync(Org, project)).Standard!.KeyId.Should().Be(_standard.KeyId);
    }

    private static string UnexpectedFailureOf(string project)
    {
        return $"The re-wrap of the Hsm secrets of {Org}.{project} is not complete: a stored version failed unexpectedly";
    }

    // The hourly run, for this project only: the suite's other projects have keys of other providers.
    private async Task RunAsync(string project)
    {
        var store = new OneProjectStore(Store, project);
        var maintenance = ActivatorUtilities.CreateInstance<CosmosKeyValueMaintenanceService>(
            Context.Services, new IKeyEncryptionProvider[] { _standard, _hsm, _customer }, store, _availability, _deletion, _logger);
        await maintenance.RunAsync(TestContext.Current.CancellationToken);
    }

    private async Task<string> CreateProjectAsync(string name)
    {
        var project = await Context.CreateProjectWithAccessPointAsync($"former-{name}");
        await AllowAsync(project, WithHsm);
        return project;
    }

    private Task<KeyValuePolicy> AllowAsync(string project, params KeyValueProtection[] levels)
    {
        return _policies.UpdateAsync(Org, project, new KeyValuePolicyUpdate { AllowedProtections = levels }, Admin);
    }

    private Task SetCustomerKeyAsync(string project, string keyUri)
    {
        return _policies.UpdateAsync(Org, project, new KeyValuePolicyUpdate { Byok = new ByokSettingsUpdate { KeyUri = keyUri, TenantId = Guid.NewGuid().ToString() } }, Admin);
    }

    private Task SetAsync(string project, string key, string value, string view = View)
    {
        return _keyValues.SetAsync(Org, project, view, key, new KeyValueWrite { Protection = KeyValueProtection.Hsm, Value = value }, Admin);
    }

    // The stored envelopes of the level that name another key than the current one: the query of the rollout's proof.
    private async Task<int> CountFormerAsync(string project)
    {
        var repository = Context.Services.GetRequiredService<IContainerRepositoryProvider>().GetOrganizationContainer(Org);
        var query = repository.WithOrganization(new Microsoft.Azure.Cosmos.QueryDefinition(
                "SELECT VALUE COUNT(1) FROM c WHERE c.Organization = @organization AND STARTSWITH(c.PartitionKey, @prefix) "
                + "AND c.Content.Protection = 'Hsm' AND NOT CONTAINS(c.Content.Encrypted.KeyId, @name)")
            .WithParameter("@prefix", $"{project}.")
            .WithParameter("@name", $"/keys/{NewName}"));
        using var iterator = repository.Container.GetItemQueryIterator<int>(query, requestOptions: repository.QueryOptions());
        var count = 0;

        while (iterator.HasMoreResults)
        {
            count += (await iterator.ReadNextAsync(TestContext.Current.CancellationToken)).Sum();
        }

        return count;
    }

    private sealed class OneProjectStore(IKeyValuePolicyStore inner, string listed) : IKeyValuePolicyStore
    {
        public Task<KeyValuePolicy> GetAsync(string organization, string project, CancellationToken cancellationToken = default) => inner.GetAsync(organization, project, cancellationToken);

        public Task<KeyValuePolicy> GetCurrentAsync(string organization, string project, CancellationToken cancellationToken = default) => inner.GetCurrentAsync(organization, project, cancellationToken);

        public Task<KeyValueScope> GetScopeAsync(string organization, string project, CancellationToken cancellationToken = default) => inner.GetScopeAsync(organization, project, cancellationToken);

        public Task<KeyValuePolicy> SetAsync(string organization, string project, KeyValuePolicy policy, AccessCaller caller, CancellationToken cancellationToken = default) => inner.SetAsync(organization, project, policy, caller, cancellationToken);

        public async Task<IReadOnlyList<(string Organization, string Project, KeyValuePolicy Policy, KeyValueScope Scope)>> ListAsync(CancellationToken cancellationToken = default)
        {
            return (await inner.ListAsync(cancellationToken)).Where(entry => entry.Project == listed).ToList();
        }
    }

    private sealed class SwitchableDeletionState : IDeletionStateReader
    {
        public bool IsDeleted { get; set; }

        public Task<DeletionState> GetStateAsync(string organization, string? project, bool allowCached, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(IsDeleted ? DeletionState.None with { Project = Notice(organization, project) } : DeletionState.None);
        }

        public Task<IReadOnlySet<string>> GetDeletedKeysAsync(IEnumerable<string> accessPointKeys, CancellationToken cancellationToken = default)
        {
            return Task.FromResult<IReadOnlySet<string>>(new HashSet<string>());
        }

        private static DeletionNotice Notice(string organization, string? project) => new()
        {
            Kind = DeletionTargetKind.Project,
            Organization = organization,
            Project = project,
            DeletionId = Guid.CreateVersion7().ToString("N"),
            DeletedAt = DateTimeOffset.UtcNow,
            DeletedBy = AuditActor.Account("admin"),
            PurgeAfter = DateTimeOffset.UtcNow.AddDays(30),
        };
    }

    private sealed class SwitchableAvailability : IDeploymentAvailability
    {
        public DeploymentAvailability Current { get; private set; } = new(new MachineAuthenticationOptions());

        public void TurnOff(params KeyValueProtection[] protections) => Current = new DeploymentAvailability(new MachineAuthenticationOptions(), protections);

        public ValueTask<DeploymentAvailability> GetForAsync(MachineCredentialKind kind, CancellationToken cancellationToken = default) => ValueTask.FromResult(Current);

        public ValueTask<DeploymentAvailability> GetForAsync(KeyValueProtection protection, CancellationToken cancellationToken = default) => ValueTask.FromResult(Current);
    }

    private sealed class RecordingLogger : ILogger<CosmosKeyValueMaintenanceService>
    {
        private readonly ConcurrentQueue<(LogLevel Level, string Message)> _entries = new();

        public IReadOnlyList<string> Errors => MessagesOf(LogLevel.Error);

        public IReadOnlyList<string> Warnings => MessagesOf(LogLevel.Warning);

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            _entries.Enqueue((logLevel, formatter(state, exception)));
        }

        private string[] MessagesOf(LogLevel level) => _entries.Where(entry => entry.Level == level).Select(entry => entry.Message).ToArray();
    }
}
