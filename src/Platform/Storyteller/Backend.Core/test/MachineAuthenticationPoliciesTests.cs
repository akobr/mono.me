using _42.Platform.Storyteller.Accessing;

namespace _42.Platform.Storyteller.Backend.Core.UnitTests;

public class MachineAuthenticationPoliciesTests
{
    private readonly MachineAuthenticationOptions _options = new()
    {
        DefaultCredentialKind = MachineCredentialKind.ApiKey,
        CertificateLifetimeDays = 365,
        MinCertificateLifetimeDays = 1,
        MaxCertificateLifetimeDays = 3650,
    };

    [Fact]
    public void Resolve_WithoutAStoredPolicy_EnablesTheDeploymentDefault()
    {
        var policy = MachineAuthenticationPolicies.Resolve(null, _options);

        policy.EnabledCredentialKinds.ShouldBe([MachineCredentialKind.ApiKey]);
        policy.CredentialKind.ShouldBe(MachineCredentialKind.ApiKey);
        policy.CertificateLifetimeDays.ShouldBe(365);
    }

    [Fact]
    public void Resolve_LegacyPolicy_EnablesOnlyItsKind()
    {
        var stored = new MachineAuthenticationPolicy { CredentialKind = MachineCredentialKind.Certificate, CertificateLifetimeDays = 90 };

        var policy = MachineAuthenticationPolicies.Resolve(stored, _options);

        policy.EnabledCredentialKinds.ShouldBe([MachineCredentialKind.Certificate]);
        policy.CredentialKind.ShouldBe(MachineCredentialKind.Certificate);
        policy.CertificateLifetimeDays.ShouldBe(90);
    }

    [Fact]
    public void Resolve_EnabledKinds_AreDistinctInEnumOrderAndTheFirstListedIsTheDefault()
    {
        var stored = new MachineAuthenticationPolicy
        {
            EnabledCredentialKinds = [MachineCredentialKind.ClientCredentials, MachineCredentialKind.ApiKey, MachineCredentialKind.ClientCredentials],
        };

        var policy = MachineAuthenticationPolicies.Resolve(stored, _options);

        policy.EnabledCredentialKinds.ShouldBe([MachineCredentialKind.ApiKey, MachineCredentialKind.ClientCredentials]);
        policy.CredentialKind.ShouldBe(MachineCredentialKind.ClientCredentials);
    }

    [Fact]
    public void Resolve_ADefaultThatIsNotEnabled_FallsBackToTheFirstEnabledKind()
    {
        var stored = new MachineAuthenticationPolicy
        {
            EnabledCredentialKinds = [MachineCredentialKind.Certificate],
            CredentialKind = MachineCredentialKind.ApiKey,
        };

        MachineAuthenticationPolicies.Resolve(stored, _options).CredentialKind.ShouldBe(MachineCredentialKind.Certificate);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(5000, 3650)]
    public void Resolve_ClampsTheLifetimeToTheDeploymentBounds(int stored, int expected)
    {
        var policy = MachineAuthenticationPolicies.Resolve(new MachineAuthenticationPolicy { CredentialKind = MachineCredentialKind.Certificate, CertificateLifetimeDays = stored }, _options);

        policy.CertificateLifetimeDays.ShouldBe(expected);
    }

    [Fact]
    public void Resolve_UnknownKindsAreDropped()
    {
        var stored = new MachineAuthenticationPolicy { EnabledCredentialKinds = [(MachineCredentialKind)42, MachineCredentialKind.Certificate] };

        var policy = MachineAuthenticationPolicies.Resolve(stored, _options);

        policy.EnabledCredentialKinds.ShouldBe([MachineCredentialKind.Certificate]);
        policy.CredentialKind.ShouldBe(MachineCredentialKind.Certificate);
    }

    [Fact]
    public void Validate_AcceptsAPolicyWithEnabledKindsADefaultAndALifetime()
    {
        var policy = new MachineAuthenticationPolicy
        {
            EnabledCredentialKinds = [MachineCredentialKind.ApiKey, MachineCredentialKind.Certificate],
            CredentialKind = MachineCredentialKind.Certificate,
            CertificateLifetimeDays = 90,
        };

        MachineAuthenticationPolicies.Validate(policy, _options).ShouldBeNull();
    }

    [Fact]
    public void Validate_AcceptsALegacyPolicy()
    {
        MachineAuthenticationPolicies.Validate(new MachineAuthenticationPolicy { CredentialKind = MachineCredentialKind.ClientCredentials }, _options).ShouldBeNull();
    }

    [Fact]
    public void Validate_RejectsAPolicyWithoutAnyKind()
    {
        MachineAuthenticationPolicies.Validate(new MachineAuthenticationPolicy { EnabledCredentialKinds = [] }, _options)
            .ShouldBe("Enable at least one machine credential kind.");
        MachineAuthenticationPolicies.Validate(null, _options).ShouldNotBeNull();
    }

    [Fact]
    public void Validate_RejectsAnUnknownKind()
    {
        var policy = new MachineAuthenticationPolicy { EnabledCredentialKinds = [MachineCredentialKind.ApiKey, (MachineCredentialKind)7] };

        MachineAuthenticationPolicies.Validate(policy, _options).ShouldBe("The machine credential kind 7 doesn't exist.");
    }

    [Fact]
    public void Validate_RejectsADefaultThatIsNotEnabled()
    {
        var policy = new MachineAuthenticationPolicy
        {
            EnabledCredentialKinds = [MachineCredentialKind.Certificate],
            CredentialKind = MachineCredentialKind.ApiKey,
        };

        MachineAuthenticationPolicies.Validate(policy, _options).ShouldBe("The default credential kind ApiKey is not one of the enabled kinds.");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3651)]
    public void Validate_RejectsALifetimeOutOfBounds(int days)
    {
        var policy = new MachineAuthenticationPolicy { CredentialKind = MachineCredentialKind.Certificate, CertificateLifetimeDays = days };

        MachineAuthenticationPolicies.Validate(policy, _options).ShouldBe("The certificate lifetime must be between 1 and 3650 days.");
    }

    [Fact]
    public void Normalize_OrdersTheKindsAndFillsTheDefaultButKeepsAMissingLifetime()
    {
        var requested = new MachineAuthenticationPolicy
        {
            EnabledCredentialKinds = [MachineCredentialKind.CertificateAndApiKey, MachineCredentialKind.ApiKey],
        };

        var normalized = MachineAuthenticationPolicies.Normalize(requested);

        normalized.EnabledCredentialKinds.ShouldBe([MachineCredentialKind.ApiKey, MachineCredentialKind.CertificateAndApiKey]);
        normalized.CredentialKind.ShouldBe(MachineCredentialKind.CertificateAndApiKey);
        normalized.CertificateLifetimeDays.ShouldBeNull();
    }

    [Fact]
    public void Normalize_LegacyPolicy_ListsItsKind()
    {
        var normalized = MachineAuthenticationPolicies.Normalize(new MachineAuthenticationPolicy { CredentialKind = MachineCredentialKind.Certificate });

        normalized.EnabledCredentialKinds.ShouldBe([MachineCredentialKind.Certificate]);
        normalized.CredentialKind.ShouldBe(MachineCredentialKind.Certificate);
    }

    [Theory]
    [InlineData(MachineCredentialKind.ApiKey, true)]
    [InlineData(MachineCredentialKind.Certificate, true)]
    [InlineData(MachineCredentialKind.CertificateAndApiKey, false)]
    [InlineData(MachineCredentialKind.ClientCredentials, false)]
    [InlineData(MachineCredentialKind.Federated, false)]
    public void IsEnabled_ChecksTheEnabledKinds(MachineCredentialKind kind, bool expected)
    {
        var policy = new MachineAuthenticationPolicy { EnabledCredentialKinds = [MachineCredentialKind.ApiKey, MachineCredentialKind.Certificate] };

        policy.IsEnabled(kind).ShouldBe(expected);
    }

    [Theory]
    [InlineData(MachineCredentialKind.ApiKey, false, true, true)]
    [InlineData(MachineCredentialKind.ApiKey, true, false, false)]
    [InlineData(MachineCredentialKind.Certificate, true, false, true)]
    [InlineData(MachineCredentialKind.Certificate, false, true, false)]
    [InlineData(MachineCredentialKind.CertificateAndApiKey, true, true, true)]
    [InlineData(MachineCredentialKind.CertificateAndApiKey, false, true, false)]
    [InlineData(MachineCredentialKind.CertificateAndApiKey, true, false, false)]
    [InlineData(MachineCredentialKind.ClientCredentials, true, true, false)]
    [InlineData(MachineCredentialKind.Federated, true, true, false)]
    [InlineData(MachineCredentialKind.Federated, true, false, false)]
    [InlineData(MachineCredentialKind.Federated, false, true, false)]
    [InlineData(MachineCredentialKind.Federated, false, false, false)]
    public void IsSatisfiedBy_RequiresWhatTheKindNeeds(MachineCredentialKind kind, bool hasCertificate, bool hasApiKey, bool expected)
    {
        kind.IsSatisfiedBy(hasCertificate, hasApiKey).ShouldBe(expected);
    }

    [Theory]
    [InlineData(new[] { MachineCredentialKind.CertificateAndApiKey }, true)]
    [InlineData(new[] { MachineCredentialKind.ApiKey, MachineCredentialKind.CertificateAndApiKey }, true)]
    [InlineData(new[] { MachineCredentialKind.ApiKey, MachineCredentialKind.Certificate }, false)]
    [InlineData(new[] { MachineCredentialKind.ClientCredentials }, false)]
    [InlineData(new[] { MachineCredentialKind.Federated }, false)]
    public void AllowsSharedCertificates_FollowsCertificateAndApiKey(MachineCredentialKind[] kinds, bool expected)
    {
        new MachineAuthenticationPolicy { EnabledCredentialKinds = kinds }.AllowsSharedCertificates().ShouldBe(expected);
    }

    [Fact]
    public void AllowsSharedCertificates_LegacyPolicy_FollowsItsOneKind()
    {
        new MachineAuthenticationPolicy { CredentialKind = MachineCredentialKind.CertificateAndApiKey }.AllowsSharedCertificates().ShouldBeTrue();
        new MachineAuthenticationPolicy { CredentialKind = MachineCredentialKind.Certificate }.AllowsSharedCertificates().ShouldBeFalse();
    }

    [Theory]
    [InlineData(MachineCredentialKind.ApiKey, false)]
    [InlineData(MachineCredentialKind.Certificate, true)]
    [InlineData(MachineCredentialKind.CertificateAndApiKey, true)]
    [InlineData(MachineCredentialKind.ClientCredentials, false)]
    [InlineData(MachineCredentialKind.Federated, false)]
    public void IssuesCertificate_ForTheCertificateKinds(MachineCredentialKind kind, bool expected)
    {
        kind.IssuesCertificate().ShouldBe(expected);
    }

    [Theory]
    [InlineData(MachineCredentialKind.ApiKey, true)]
    [InlineData(MachineCredentialKind.Certificate, false)]
    [InlineData(MachineCredentialKind.CertificateAndApiKey, true)]
    [InlineData(MachineCredentialKind.ClientCredentials, false)]
    [InlineData(MachineCredentialKind.Federated, false)]
    public void HasApiKey_ForTheKindsWithAnApiKey(MachineCredentialKind kind, bool expected)
    {
        kind.HasApiKey().ShouldBe(expected);
    }

    // Every kind is covered above, so a new kind has to decide whether it has an API key.
    [Fact]
    public void HasApiKey_CoversEveryKind()
    {
        Enum.GetValues<MachineCredentialKind>().Length.ShouldBe(5);
    }

    [Fact]
    public void Resolve_Federated_IsEnabledLastInEnumOrder()
    {
        var stored = new MachineAuthenticationPolicy
        {
            EnabledCredentialKinds = [MachineCredentialKind.Federated, MachineCredentialKind.ApiKey],
        };

        var policy = MachineAuthenticationPolicies.Resolve(stored, _options);

        policy.EnabledCredentialKinds.ShouldBe([MachineCredentialKind.ApiKey, MachineCredentialKind.Federated]);
        policy.CredentialKind.ShouldBe(MachineCredentialKind.Federated);
        policy.IsEnabled(MachineCredentialKind.Federated).ShouldBeTrue();
    }

    [Fact]
    public void Resolve_WithoutFederated_DoesNotEnableIt()
    {
        var policy = MachineAuthenticationPolicies.Resolve(new MachineAuthenticationPolicy { EnabledCredentialKinds = [MachineCredentialKind.ApiKey, MachineCredentialKind.ClientCredentials] }, _options);

        policy.IsEnabled(MachineCredentialKind.Federated).ShouldBeFalse();
        MachineAuthenticationPolicies.Resolve(null, _options).IsEnabled(MachineCredentialKind.Federated).ShouldBeFalse();
    }

    [Fact]
    public void Validate_AcceptsFederatedAsAnEnabledAndDefaultKind()
    {
        var policy = new MachineAuthenticationPolicy
        {
            EnabledCredentialKinds = [MachineCredentialKind.Certificate, MachineCredentialKind.Federated],
            CredentialKind = MachineCredentialKind.Federated,
        };

        MachineAuthenticationPolicies.Validate(policy, _options).ShouldBeNull();
        MachineAuthenticationPolicies.Validate(new MachineAuthenticationPolicy { CredentialKind = MachineCredentialKind.Federated }, _options).ShouldBeNull();
    }

    [Fact]
    public void Federated_KeepsItsStoredValue()
    {
        ((int)MachineCredentialKind.Federated).ShouldBe(4);
        Enum.GetNames<MachineCredentialKind>().ShouldBe(["ApiKey", "Certificate", "CertificateAndApiKey", "ClientCredentials", "Federated"]);
    }

    [Fact]
    public void Resolve_LeavesOutTheKindsTheDeploymentTurnsOff()
    {
        var stored = new MachineAuthenticationPolicy
        {
            EnabledCredentialKinds = [MachineCredentialKind.ApiKey, MachineCredentialKind.Certificate, MachineCredentialKind.CertificateAndApiKey],
            CredentialKind = MachineCredentialKind.Certificate,
        };

        var policy = MachineAuthenticationPolicies.Resolve(stored, CertificatesTurnedOff());

        policy.EnabledCredentialKinds.ShouldBe([MachineCredentialKind.ApiKey]);
        policy.CredentialKind.ShouldBe(MachineCredentialKind.ApiKey);
        policy.AllowsSharedCertificates().ShouldBeFalse();
    }

    // The deployment's default would let the old API keys of a project of certificates in again (424-480).
    [Fact]
    public void Resolve_APolicyWithOnlyTurnedOffKinds_EnablesNoKind()
    {
        MachineAuthenticationPolicy[] stored =
        [
            new() { EnabledCredentialKinds = [MachineCredentialKind.Certificate] },
            new() { EnabledCredentialKinds = [MachineCredentialKind.Certificate, MachineCredentialKind.CertificateAndApiKey], CredentialKind = MachineCredentialKind.Certificate },
            new() { CredentialKind = MachineCredentialKind.CertificateAndApiKey },
        ];

        foreach (var policy in stored.Select(policy => MachineAuthenticationPolicies.Resolve(policy, CertificatesTurnedOff())))
        {
            policy.EnabledCredentialKinds.ShouldBeEmpty();
            policy.CredentialKind.ShouldBeNull();
            policy.CertificateLifetimeDays.ShouldNotBeNull();
            policy.AllowsSharedCertificates().ShouldBeFalse();
            Enum.GetValues<MachineCredentialKind>().ShouldAllBe(kind => !policy.IsEnabled(kind));
        }
    }

    [Fact]
    public void Resolve_APolicyWithOnlyUnknownKinds_EnablesNoKind()
    {
        var policy = MachineAuthenticationPolicies.Resolve(new MachineAuthenticationPolicy { EnabledCredentialKinds = [(MachineCredentialKind)99] }, _options);

        policy.EnabledCredentialKinds.ShouldBeEmpty();
        policy.CredentialKind.ShouldBeNull();
    }

    [Fact]
    public void Resolve_WithoutARequestedKind_EnablesTheDeploymentDefault()
    {
        foreach (var stored in new[] { null, new MachineAuthenticationPolicy(), new MachineAuthenticationPolicy { EnabledCredentialKinds = [] } })
        {
            var policy = MachineAuthenticationPolicies.Resolve(stored, CertificatesTurnedOff());

            policy.EnabledCredentialKinds.ShouldBe([MachineCredentialKind.ApiKey]);
            policy.CredentialKind.ShouldBe(MachineCredentialKind.ApiKey);
        }
    }

    // A turned-off kind is no mistake in the policy: FindNotOffered refuses it, with its own error code (424-458).
    [Fact]
    public void Validate_ATurnedOffKind_IsWellFormed()
    {
        var policy = new MachineAuthenticationPolicy { EnabledCredentialKinds = [MachineCredentialKind.ApiKey, MachineCredentialKind.CertificateAndApiKey] };

        MachineAuthenticationPolicies.Validate(policy, CertificatesTurnedOff()).ShouldBeNull();
        MachineAuthenticationPolicies.Validate(policy, _options).ShouldBeNull();
    }

    [Fact]
    public void FindNotOffered_IsTheTurnedOffKindTheProjectDoesNotHave()
    {
        var requested = new MachineAuthenticationPolicy { EnabledCredentialKinds = [MachineCredentialKind.ApiKey, MachineCredentialKind.CertificateAndApiKey] };
        var options = CertificatesTurnedOff();

        MachineAuthenticationPolicies.FindNotOffered(requested, null, options).ShouldBe(MachineCredentialKind.CertificateAndApiKey);
        MachineAuthenticationPolicies.FindNotOffered(requested, new MachineAuthenticationPolicy { EnabledCredentialKinds = [MachineCredentialKind.Certificate] }, options)
            .ShouldBe(MachineCredentialKind.CertificateAndApiKey, "another certificate kind");
        MachineAuthenticationPolicies.FindNotOffered(requested, null, _options).ShouldBeNull("nothing is turned off");
    }

    // A client sends back what it read, which may be older than the switch.
    [Fact]
    public void FindNotOffered_AKindTheProjectHas_MayBeNamed()
    {
        var policy = new MachineAuthenticationPolicy { EnabledCredentialKinds = [MachineCredentialKind.ApiKey, MachineCredentialKind.CertificateAndApiKey] };

        MachineAuthenticationPolicies.FindNotOffered(policy, policy, CertificatesTurnedOff()).ShouldBeNull();
        MachineAuthenticationPolicies.FindNotOffered(policy, new MachineAuthenticationPolicy { CredentialKind = MachineCredentialKind.CertificateAndApiKey }, CertificatesTurnedOff())
            .ShouldBeNull("a legacy policy enables its one kind");
    }

    [Fact]
    public void KeptKinds_AreTheOnesThatNoClientSees()
    {
        var stored = new MachineAuthenticationPolicy { EnabledCredentialKinds = [MachineCredentialKind.ApiKey, MachineCredentialKind.Certificate, MachineCredentialKind.Federated] };
        var requested = new MachineAuthenticationPolicy { EnabledCredentialKinds = [MachineCredentialKind.ApiKey] };
        var normalized = MachineAuthenticationPolicies.Normalize(requested);

        var kept = MachineAuthenticationPolicies.GetKeptKinds(requested, stored, CertificatesTurnedOff());

        kept.ShouldBe([MachineCredentialKind.Certificate], "Federated was offered, so leaving it out disables it");
        var updated = normalized.Keep(kept);
        updated.EnabledCredentialKinds.ShouldBe([MachineCredentialKind.ApiKey, MachineCredentialKind.Certificate]);
        updated.CredentialKind.ShouldBe(MachineCredentialKind.ApiKey);
        MachineAuthenticationPolicies.GetKeptKinds(requested, stored, _options).ShouldBeEmpty("nothing is turned off");
        MachineAuthenticationPolicies.GetKeptKinds(requested, null, CertificatesTurnedOff()).ShouldBeEmpty();
        normalized.Keep([]).ShouldBeSameAs(normalized);
    }

    // The deployment offered the kind again between the read and the save: the client still sends back what it read.
    [Fact]
    public void KeptKinds_IncludeWhatTheClientReadAsTurnedOff()
    {
        var stored = new MachineAuthenticationPolicy { EnabledCredentialKinds = [MachineCredentialKind.ApiKey, MachineCredentialKind.Certificate] };
        var requested = new MachineAuthenticationPolicy
        {
            EnabledCredentialKinds = [MachineCredentialKind.ApiKey],
            TurnedOffCredentialKinds = [MachineCredentialKind.Certificate, MachineCredentialKind.Federated],
        };

        MachineAuthenticationPolicies.GetKeptKinds(requested, stored, _options)
            .ShouldBe([MachineCredentialKind.Certificate], "the project doesn't have Federated, so naming it enables nothing");
    }

    // The kinds come back with the deployment's switch, since the stored policy never lost them.
    [Fact]
    public void Resolve_NamesTheKindsOfTheProjectThatAreTurnedOff()
    {
        var stored = new MachineAuthenticationPolicy { EnabledCredentialKinds = [MachineCredentialKind.CertificateAndApiKey, MachineCredentialKind.ApiKey, MachineCredentialKind.Certificate] };

        MachineAuthenticationPolicies.Resolve(stored, CertificatesTurnedOff()).TurnedOffCredentialKinds
            .ShouldBe([MachineCredentialKind.Certificate, MachineCredentialKind.CertificateAndApiKey]);
        MachineAuthenticationPolicies.Resolve(stored, _options).TurnedOffCredentialKinds.ShouldBeNull();
        MachineAuthenticationPolicies.Resolve(null, CertificatesTurnedOff()).TurnedOffCredentialKinds.ShouldBeNull("the project asked for none of them");
    }

    // An answer only: a client that sends back what it read must not store it.
    [Fact]
    public void Normalize_DropsTheTurnedOffKindsOfAnAnswer()
    {
        var policy = new MachineAuthenticationPolicy
        {
            EnabledCredentialKinds = [MachineCredentialKind.ApiKey],
            TurnedOffCredentialKinds = [MachineCredentialKind.Certificate],
        };

        MachineAuthenticationPolicies.Normalize(policy).TurnedOffCredentialKinds.ShouldBeNull();
    }

    [Fact]
    public void ValidateOptions_TheDefaultKindTurnedOff_IsRefused()
    {
        var options = CertificatesTurnedOff();
        options.DefaultCredentialKind = MachineCredentialKind.Certificate;

        MachineAuthenticationPolicies.ValidateOptions(options)
            .ShouldBe("MachineAuth:DefaultCredentialKind Certificate is turned off by MachineAuth:DisabledCredentialKinds.");
        MachineAuthenticationPolicies.ValidateOptions(CertificatesTurnedOff()).ShouldBeNull();
        MachineAuthenticationPolicies.ValidateOptions(_options).ShouldBeNull();
    }

    [Fact]
    public void ValidateOptions_AnUnknownTurnedOffKind_IsRefused()
    {
        var options = new MachineAuthenticationOptions { DisabledCredentialKinds = [(MachineCredentialKind)99] };

        MachineAuthenticationPolicies.ValidateOptions(options)
            .ShouldBe("MachineAuth:DisabledCredentialKinds names 99, which is not a machine credential kind.");
    }

    [Fact]
    public void AllowsCertificates_WhileOneKindWithACertificateIsOn()
    {
        _options.AllowsCertificates().ShouldBeTrue();
        CertificatesTurnedOff().AllowsCertificates().ShouldBeFalse();

        new MachineAuthenticationOptions { DisabledCredentialKinds = [MachineCredentialKind.Certificate] }.AllowsCertificates().ShouldBeTrue();
        new MachineAuthenticationOptions { DisabledCredentialKinds = [MachineCredentialKind.CertificateAndApiKey] }.AllowsCertificates().ShouldBeTrue();
        new MachineAuthenticationOptions { DisabledCredentialKinds = [MachineCredentialKind.ApiKey] }.AllowsCertificates().ShouldBeTrue();
    }

    private MachineAuthenticationOptions CertificatesTurnedOff()
    {
        return new MachineAuthenticationOptions
        {
            DefaultCredentialKind = _options.DefaultCredentialKind,
            CertificateLifetimeDays = _options.CertificateLifetimeDays,
            MinCertificateLifetimeDays = _options.MinCertificateLifetimeDays,
            MaxCertificateLifetimeDays = _options.MaxCertificateLifetimeDays,
            DisabledCredentialKinds = [MachineCredentialKind.Certificate, MachineCredentialKind.CertificateAndApiKey],
        };
    }
}
