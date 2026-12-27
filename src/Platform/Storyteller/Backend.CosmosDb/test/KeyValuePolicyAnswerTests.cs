#nullable enable

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Features;
using _42.Platform.Storyteller.KeyValues;
using _42.Platform.Storyteller.KeyValues.Protection;
using _42.Platform.Storyteller.KeyValues.Policy;
using FluentAssertions;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;

namespace _42.Platform.Storyteller.Backend.CosmosDb.UnitTests;

// The answer of a change says which machines can be chosen, from the machine policy of the project. That is read before
// anything changes: a read that fails later would report a stored change, an opened setting or a new key as failed.
public class KeyValuePolicyAnswerTests
{
    private static readonly KeyValueCaller Admin = KeyValueCaller.WithSecrets(AuditActor.Account("admin"));

    private readonly MemoryPolicyStore _store = new();
    private readonly SavedPolicyMachines _machines;
    private readonly FakeKeyEncryptionProvider _standard = new();
    private readonly CosmosKeyValuePolicyService _policies;

    public KeyValuePolicyAnswerTests()
    {
        _machines = new SavedPolicyMachines(_store);
        _policies = new CosmosKeyValuePolicyService(
            _store,
            [_standard, new FakeCustomerKeyProvider()],
            new Mock<IContainerRepositoryProvider>(MockBehavior.Strict).Object,
            Options.Create(new KeyValueOptions()),
            _machines,
            new AppSettingsAvailability(),
            UnlimitedOrganizationPlans.Instance);
    }

    [Theory]
    [InlineData("update")]
    [InlineData("verify")]
    [InlineData("rotate")]
    public async Task AChange_IsAnsweredWithoutAReadAfterTheSave(string change)
    {
        var answer = await ChangeAsync(change);

        answer.Version.Should().Be(2);
        answer.SecretDeliveryOptions.Should().HaveCount(2);
        _machines.Reads.Should().Be(1);
        _store.Policy.Version.Should().Be(2);
        _store.Policy.SecretDeliveryOptions.Should().BeNull("the options are never stored");
    }

    [Theory]
    [InlineData("update")]
    [InlineData("verify")]
    [InlineData("rotate")]
    public async Task AFailedReadOfTheMachinePolicy_ChangesNothing(string change)
    {
        _machines.IsUnavailable = true;

        var act = () => ChangeAsync(change);

        await act.Should().ThrowAsync<TimeoutException>();
        _store.Policy.Version.Should().Be(1);
        _standard.CurrentVersion.Should().Be("1", "the key is not rotated either");
    }

    private Task<KeyValuePolicy> ChangeAsync(string change)
    {
        return change switch
        {
            "update" => _policies.UpdateAsync("acme", "billing", new KeyValuePolicyUpdate { SecretDeliveryKinds = [] }, Admin),
            "verify" => _policies.VerifyByokAsync("acme", "billing", Admin),
            _ => _policies.RotateAsync("acme", "billing", KeyValueProtection.Standard, Admin),
        };
    }

    // A stored policy at version 1: only machines with a certificate, and a customer key that verifies.
    private sealed class MemoryPolicyStore : IKeyValuePolicyStore
    {
        public KeyValuePolicy Policy { get; private set; } = new()
        {
            SecretDeliveryKinds = [SecretDeliveryKind.Certificate],
            Byok = new ByokSettings { KeyUri = "https://customer.vault.azure.net/keys/good", TenantId = "tenant" },
            Version = 1,
        };

        public Task<KeyValuePolicy> GetAsync(string organization, string project, CancellationToken cancellationToken = default) => Task.FromResult(Policy);

        public Task<KeyValuePolicy> GetCurrentAsync(string organization, string project, CancellationToken cancellationToken = default) => Task.FromResult(Policy);

        public Task<KeyValueScope> GetScopeAsync(string organization, string project, CancellationToken cancellationToken = default) => Task.FromResult(new KeyValueScope(organization, project, Instance: null));

        public Task<KeyValuePolicy> SetAsync(string organization, string project, KeyValuePolicy policy, AccessCaller caller, CancellationToken cancellationToken = default)
        {
            Policy = policy;
            return Task.FromResult(policy);
        }

        public Task<IReadOnlyList<(string Organization, string Project, KeyValuePolicy Policy, KeyValueScope Scope)>> ListAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    // The machine policy, which can't be read any more once the key/value policy was saved.
    private sealed class SavedPolicyMachines(MemoryPolicyStore policies) : IMachineAuthenticationPolicyStore
    {
        public bool IsUnavailable { get; set; }

        public int Reads { get; private set; }

        public Task<MachineAuthenticationPolicy?> GetAsync(string organization, string project)
        {
            Reads++;
            return IsUnavailable || policies.Policy.Version > 1
                ? Task.FromException<MachineAuthenticationPolicy?>(new TimeoutException())
                : Task.FromResult<MachineAuthenticationPolicy?>(new MachineAuthenticationPolicy { CredentialKind = MachineCredentialKind.Certificate });
        }

        public Task SetAsync(string organization, string project, MachineAuthenticationPolicy policy, AccessCaller caller, MachineAuthenticationPrecondition? expected = null) => throw new NotSupportedException();
    }
}
