using System;
using System.Collections.Generic;
using System.IO.Abstractions;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using _42.Platform.Cli.Commands.KeyValues;
using _42.Platform.Storyteller.KeyValues.ClientEncryption;
using _42.Platform.Storyteller.Sdk;
using Moq;
using Shouldly;
using Xunit;

namespace _42.Platform.Cli.UnitTests.Commands.KeyValues;

// The project-scoped commands: policy, recipients, audit, usage, and the re-encryption of hyok values.
public class KeyValueProjectCommandTests
{
    private readonly RecordingConsole _console = new();
    private readonly Mock<IKeyValuesApiClient> _api = new();

    [Fact]
    public async Task PolicySet_SendsOnlyTheGivenMembers()
    {
        KeyValuePolicyUpdate? sent = null;
        _api.Setup(api => api.SetKeyValuePolicyAsync("org1", "proj1", It.IsAny<KeyValuePolicyUpdate>()))
            .Callback<string, string, KeyValuePolicyUpdate, CancellationToken>((_, _, update, _) => sent = update)
            .ReturnsAsync(new KeyValuePolicy { Version = 2 });

        var exitCode = await new KeyValuePolicySetCommand(_console.Object, KeyValueTestContext.Create().Object, _api.Object) { Allow = ["public", "standard", "HSM"], RequireMtls = "false", HsmRotationDays = 90 }.OnExecuteAsync();
        var nothing = await new KeyValuePolicySetCommand(_console.Object, KeyValueTestContext.Create().Object, _api.Object).OnExecuteAsync();
        var badBool = await new KeyValuePolicySetCommand(_console.Object, KeyValueTestContext.Create().Object, _api.Object) { RequireMtls = "maybe" }.OnExecuteAsync();

        exitCode.ShouldBe(ExitCodes.SUCCESS);
        sent!.AllowedProtections.ShouldBe([AllowedProtections2.Public, AllowedProtections2.Standard, AllowedProtections2.Hsm]);
        sent.DefaultSecretProtection.ShouldBeNull("not given, so kept");
        sent.RequireMtlsForSecretDelivery.ShouldBe(false);
        sent.HsmRotationInterval.ShouldBe("90.00:00:00");
        sent.Byok.ShouldBeNull();
        nothing.ShouldBe(ExitCodes.ERROR_WRONG_INPUT);
        badBool.ShouldBe(ExitCodes.ERROR_WRONG_INPUT);
        _console.Lines.ShouldContain(line => line.Contains("is at version 2"));
    }

    // Both members, so an API that knows only RequireMtlsForSecretDelivery closes the secrets rather than leaving them open.
    [Theory]
    [InlineData(new[] { "certificate" }, new[] { SecretDeliveryKinds2.Certificate }, "It gives secrets only to machines with a certificate.")]
    [InlineData(new[] { "Federated" }, new[] { SecretDeliveryKinds2.Federated }, "It gives secrets only to federated machines.")]
    [InlineData(new[] { "federated", "certificate", "federated" }, new[] { SecretDeliveryKinds2.Certificate, SecretDeliveryKinds2.Federated }, "It gives secrets only to machines with a certificate and federated machines.")]
    [InlineData(new[] { "federated, certificate" }, new[] { SecretDeliveryKinds2.Certificate, SecretDeliveryKinds2.Federated }, "It gives secrets only to machines with a certificate and federated machines.")]
    [InlineData(new[] { "any" }, new SecretDeliveryKinds2[0], "It gives secrets to every machine whose scopes allow it.")]
    public async Task PolicySet_SecretsFor_SendsBothMembers_AndSaysWhoGetsSecrets(string[] secretsFor, SecretDeliveryKinds2[] expected, string line)
    {
        KeyValuePolicyUpdate? sent = null;
        SetupPolicySet(update => sent = update, update => Policy(4, [.. update.SecretDeliveryKinds.Select(kind => Enum.Parse<SecretDeliveryKinds>(kind.ToString()))]));

        var exitCode = await PolicySet(secretsFor);

        exitCode.ShouldBe(ExitCodes.SUCCESS);
        sent!.SecretDeliveryKinds.ShouldBe(expected);
        sent.RequireMtlsForSecretDelivery.ShouldBe(expected.Length > 0);
        sent.AllowedProtections.ShouldBeNull();
        _console.Lines.ShouldBe(["! The policy of org1.proj1 is at version 4.", line]);
    }

    [Theory]
    [InlineData(new[] { "machines" }, null, "! 'machines' is not a value of --secrets-for. Use certificate, federated or any.")]
    [InlineData(new[] { "0" }, null, "! '0' is not a value of --secrets-for. Use certificate, federated or any.")]
    [InlineData(new[] { "certificate," }, null, "! '' is not a value of --secrets-for. Use certificate, federated or any.")]
    [InlineData(new[] { "any", "federated" }, null, "! any stands alone in --secrets-for: it gives secrets to every machine whose scopes allow it.")]
    [InlineData(new[] { "certificate,any" }, null, "! any stands alone in --secrets-for: it gives secrets to every machine whose scopes allow it.")]
    [InlineData(new[] { "federated" }, "true", "! Give --secrets-for or the older --require-mtls, not both.")]
    [InlineData(new[] { "any" }, "false", "! Give --secrets-for or the older --require-mtls, not both.")]
    public async Task PolicySet_SecretsFor_ThatIsNotClear_IsRefusedBeforeTheApi(string[] secretsFor, string? requireMtls, string message)
    {
        var exitCode = await PolicySet(secretsFor, requireMtls);

        exitCode.ShouldBe(ExitCodes.ERROR_WRONG_INPUT);
        _console.Lines.ShouldBe([message]);
        _api.VerifyNoOtherCalls();
    }

    // An API from before the option answers only RequireMtlsForSecretDelivery, which then means the machines with a certificate.
    [Fact]
    public async Task PolicySet_SecretsFor_ThatAnOlderApiIgnores_FailsAndSaysWhatHoldsNow()
    {
        SetupPolicySet(_ => { }, update => new KeyValuePolicy { Version = 5, RequireMtlsForSecretDelivery = update.RequireMtlsForSecretDelivery == true });

        var federated = await PolicySet(["federated"]);
        var certificate = await PolicySet(["certificate"]);
        var any = await PolicySet(["any"]);

        federated.ShouldBe(ExitCodes.ERROR_WRONG_INPUT);
        certificate.ShouldBe(ExitCodes.SUCCESS);
        any.ShouldBe(ExitCodes.SUCCESS);
        _console.Lines.ShouldBe(
        [
            "! The policy of org1.proj1 is at version 5.",
            "! --secrets-for was not applied: the API is older than this option. The policy now gives secrets only to machines with a certificate.",
            "An older API knows only the values certificate and any.",
            "! The policy of org1.proj1 is at version 5.",
            "It gives secrets only to machines with a certificate.",
            "! The policy of org1.proj1 is at version 5.",
            "It gives secrets to every machine whose scopes allow it.",
        ]);
    }

    // Such an API stores no choice that equals its default while the project has no policy (version 0), so nothing keeps the
    // secrets closed after its upgrade: never a success, also for the older option.
    [Theory]
    [InlineData(new[] { "certificate" }, null)]
    [InlineData(new[] { "federated" }, null)]
    [InlineData(new[] { "certificate", "federated" }, null)]
    [InlineData(null, "true")]
    public async Task PolicySet_AChoiceThatAnOlderApiDidNotStore_Fails(string[]? secretsFor, string? requireMtls)
    {
        SetupPolicySet(_ => { }, _ => new KeyValuePolicy { Version = 0, RequireMtlsForSecretDelivery = true });

        var exitCode = await PolicySet(secretsFor, requireMtls);

        exitCode.ShouldBe(ExitCodes.ERROR_WRONG_INPUT);
        _console.Lines.ShouldBe(
        [
            "! Which machines get secrets was not saved: the API is older than this setting and did not store the choice for org1.proj1.",
            "Set it again after the API is upgraded, because a project without a stored policy then gives its secrets to every machine whose scopes allow it.",
        ]);
    }

    // The older option alone says nothing about the kinds: the API keeps the machines chosen before.
    [Fact]
    public async Task PolicySet_RequireMtls_SendsOnlyTheOlderMember_AndSaysWhoGetsSecrets()
    {
        KeyValuePolicyUpdate? sent = null;
        SetupPolicySet(update => sent = update, _ => Policy(6, SecretDeliveryKinds.Federated));

        var exitCode = await PolicySet(null, requireMtls: "true");

        exitCode.ShouldBe(ExitCodes.SUCCESS);
        sent!.SecretDeliveryKinds.ShouldBeNull();
        sent.RequireMtlsForSecretDelivery.ShouldBe(true);
        _console.Lines.ShouldContain("It gives secrets only to federated machines.");
    }

    // Chosen machines without an enabled credential kind: the secrets stay closed, and the command says so after any change.
    [Theory]
    [InlineData(
        SecretDeliveryOptionAvailability.NotOffered,
        SecretDeliveryOptionAvailability.Available,
        "! The secrets stay closed for machines with a certificate: no credential kind of such machines is enabled.",
        "To open them, an Administrator changes which machines get secrets with 'sform story kv policy set --secrets-for'.")]
    [InlineData(
        SecretDeliveryOptionAvailability.Available,
        SecretDeliveryOptionAvailability.NotEnabledInProject,
        "! The secrets stay closed for federated machines: no credential kind of such machines is enabled.",
        "To open them, an Administrator adds a kind for them that this deployment offers (Federated) to the kinds of 'sform account machine machine-auth -k', or changes which machines get secrets with 'sform story kv policy set --secrets-for'.")]
    [InlineData(
        SecretDeliveryOptionAvailability.NotOffered,
        SecretDeliveryOptionAvailability.NotEnabledInProject,
        "! No machine gets the secrets of this project: it gives them only to machines with a certificate and federated machines, and no credential kind of such machines is enabled.",
        "To open them, an Administrator adds a kind for them that this deployment offers (Federated) to the kinds of 'sform account machine machine-auth -k', or changes which machines get secrets with 'sform story kv policy set --secrets-for'.")]
    public async Task PolicySet_WithAChoiceNoEnabledKindServes_Warns(SecretDeliveryOptionAvailability certificate, SecretDeliveryOptionAvailability federated, string warning, string remedy)
    {
        var policy = Policy(7, SecretDeliveryKinds.Certificate, SecretDeliveryKinds.Federated);
        policy.SecretDeliveryOptions = KeyValueTestContext.SecretDeliveryOptions(certificate, federated);
        SetupPolicySet(_ => { }, _ => policy);

        var exitCode = await new KeyValuePolicySetCommand(_console.Object, KeyValueTestContext.Create().Object, _api.Object) { HsmRotationDays = 30 }.OnExecuteAsync();

        exitCode.ShouldBe(ExitCodes.SUCCESS);
        _console.Lines.ShouldBe(["! The policy of org1.proj1 is at version 7.", warning, remedy]);
    }

    // What nobody chose needs no warning, whatever the deployment offers.
    [Fact]
    public async Task PolicySet_WithoutAChoice_DoesNotWarnAboutTheKinds()
    {
        var policy = Policy(8);
        policy.SecretDeliveryOptions = KeyValueTestContext.SecretDeliveryOptions(SecretDeliveryOptionAvailability.NotOffered, SecretDeliveryOptionAvailability.NotEnabledInProject);
        SetupPolicySet(_ => { }, _ => policy);

        await new KeyValuePolicySetCommand(_console.Object, KeyValueTestContext.Create().Object, _api.Object) { HsmRotationDays = 30 }.OnExecuteAsync();

        _console.Lines.ShouldBe(["! The policy of org1.proj1 is at version 8."]);
    }

    [Fact]
    public async Task PolicySet_WithoutAnOption_NamesEveryOption()
    {
        var exitCode = await PolicySet(null);

        exitCode.ShouldBe(ExitCodes.ERROR_WRONG_INPUT);
        _console.Lines.ShouldBe(["! Nothing to change; give at least one of --allow, --default, --secrets-for, --require-mtls, --byok-key, --byok-tenant or --hsm-rotation-days."]);
        _api.VerifyNoOtherCalls();
    }

    // "Public is always allowed": the given levels replace the stored ones, and the API refuses a list without public
    // ("Public pairs can not be disabled."), so public is always sent, first, once.
    [Theory]
    [InlineData(new[] { "byok" }, new[] { AllowedProtections2.Public, AllowedProtections2.Byok })]
    [InlineData(new[] { "standard", "hyok" }, new[] { AllowedProtections2.Public, AllowedProtections2.Standard, AllowedProtections2.Hyok })]
    [InlineData(new[] { "hsm", "PUBLIC", "hsm" }, new[] { AllowedProtections2.Public, AllowedProtections2.Hsm })]
    [InlineData(new[] { "public" }, new[] { AllowedProtections2.Public })]
    public async Task PolicySet_Allow_AlwaysSendsPublic(string[] allow, AllowedProtections2[] expected)
    {
        KeyValuePolicyUpdate? sent = null;
        _api.Setup(api => api.SetKeyValuePolicyAsync("org1", "proj1", It.IsAny<KeyValuePolicyUpdate>()))
            .Callback<string, string, KeyValuePolicyUpdate, CancellationToken>((_, _, update, _) => sent = update)
            .ReturnsAsync(new KeyValuePolicy { Version = 3 });

        var exitCode = await new KeyValuePolicySetCommand(_console.Object, KeyValueTestContext.Create().Object, _api.Object) { Allow = allow }.OnExecuteAsync();

        exitCode.ShouldBe(ExitCodes.SUCCESS);
        sent!.AllowedProtections.ShouldBe(expected);
    }

    [Fact]
    public async Task PolicySet_WithoutAllow_KeepsTheAllowedLevels()
    {
        KeyValuePolicyUpdate? sent = null;
        _api.Setup(api => api.SetKeyValuePolicyAsync("org1", "proj1", It.IsAny<KeyValuePolicyUpdate>()))
            .Callback<string, string, KeyValuePolicyUpdate, CancellationToken>((_, _, update, _) => sent = update)
            .ReturnsAsync(new KeyValuePolicy { Version = 3 });

        await new KeyValuePolicySetCommand(_console.Object, KeyValueTestContext.Create().Object, _api.Object) { Default = "standard" }.OnExecuteAsync();

        sent!.AllowedProtections.ShouldBeNull();
    }

    [Fact]
    public async Task PolicySet_ByokSettings_AndRotateOnlyStandardOrHsm()
    {
        KeyValuePolicyUpdate? sent = null;
        _api.Setup(api => api.SetKeyValuePolicyAsync("org1", "proj1", It.IsAny<KeyValuePolicyUpdate>()))
            .Callback<string, string, KeyValuePolicyUpdate, CancellationToken>((_, _, update, _) => sent = update)
            .ReturnsAsync(new KeyValuePolicy());
        _api.Setup(api => api.RotateKeyValueKeyAsync("org1", "proj1", It.IsAny<KeyValueRotateRequest>()))
            .ReturnsAsync(new KeyValuePolicy { Standard = new ProtectionKeyInfo { KeyId = "k", CurrentKeyVersion = "v2" }, Rewrap = new RewrapStatus { Protection = RewrapStatusProtection.Standard, TargetKeyVersion = "v2", StartedAt = DateTimeOffset.UnixEpoch, Processed = 0, Remaining = 12 } });

        await new KeyValuePolicySetCommand(_console.Object, KeyValueTestContext.Create().Object, _api.Object) { ByokKey = "https://customer.vault.azure.net/keys/kek", ByokTenant = "tenant" }.OnExecuteAsync();
        var rotated = await new KeyValueRotateCommand(_console.Object, KeyValueTestContext.Create().Object, _api.Object) { Protection = "standard" }.OnExecuteAsync();
        var byok = await new KeyValueRotateCommand(_console.Object, KeyValueTestContext.Create().Object, _api.Object) { Protection = "byok" }.OnExecuteAsync();

        sent!.Byok!.KeyUri.ShouldBe("https://customer.vault.azure.net/keys/kek");
        sent.Byok.TenantId.ShouldBe("tenant");
        rotated.ShouldBe(ExitCodes.SUCCESS);
        _console.Lines.ShouldContain(line => line.Contains("version v2"));
        _console.Lines.ShouldContain(line => line.Contains("12 remaining"));
        byok.ShouldBe(ExitCodes.ERROR_WRONG_INPUT);
        _api.Verify(api => api.RotateKeyValueKeyAsync("org1", "proj1", It.Is<KeyValueRotateRequest>(request => request.Protection == KeyValueRotateRequestProtection.Standard)), Times.Once);
    }

    [Fact]
    public async Task ByokSetupAndVerify_ExplainTheSteps()
    {
        _api.Setup(api => api.GetByokSetupAsync("org1", "proj1")).ReturnsAsync(new ByokSetupInfo { ClientId = "app-id", ConsentUrl = "https://login.microsoftonline.com/organizations/adminconsent?client_id=app-id", RequiredRole = "Key Vault Crypto Service Encryption User" });
        _api.Setup(api => api.VerifyByokAsync("org1", "proj1")).ReturnsAsync(new KeyValuePolicy { Byok = new ByokSettings { KeyUri = "https://c.vault.azure.net/keys/kek", TenantId = "t", Health = ByokSettingsHealth.Healthy, CurrentKeyVersion = "abc", VerifiedAt = DateTimeOffset.UnixEpoch } });

        var setup = await new KeyValueByokSetupCommand(_console.Object, KeyValueTestContext.Create().Object, _api.Object).OnExecuteAsync();
        var verify = await new KeyValueByokVerifyCommand(_console.Object, KeyValueTestContext.Create().Object, _api.Object).OnExecuteAsync();

        setup.ShouldBe(ExitCodes.SUCCESS);
        _console.Lines.ShouldContain(line => line.Contains("adminconsent?client_id=app-id"));
        _console.Lines.ShouldContain(line => line.Contains("Key Vault Crypto Service Encryption User"));
        verify.ShouldBe(ExitCodes.SUCCESS);
        _console.Lines.ShouldContain(line => line.Contains("is Healthy") && line.Contains("version abc"));
    }

    [Fact]
    public async Task Recipients_AddFromAFile_EnableDisable_RemoveAsks()
    {
        ClientEncryptionRecipientCreate? created = null;
        _api.Setup(api => api.AddRecipientAsync("org1", "proj1", It.IsAny<ClientEncryptionRecipientCreate>()))
            .Callback<string, string, ClientEncryptionRecipientCreate, CancellationToken>((_, _, create, _) => created = create)
            .ReturnsAsync(new ClientEncryptionRecipient { Id = "api", Name = "API", IsEnabled = true });
        _api.Setup(api => api.UpdateRecipientAsync("org1", "proj1", "api", It.IsAny<ClientEncryptionRecipientUpdate>()))
            .ReturnsAsync((string _, string _, string id, ClientEncryptionRecipientUpdate update, CancellationToken _) => new ClientEncryptionRecipient { Id = id, Name = id, IsEnabled = update.IsEnabled ?? true });
        var files = KeyValueTestContext.Files(("api.pem", "-----BEGIN PUBLIC KEY-----\nMIIB\n-----END PUBLIC KEY-----"));

        var added = await new KeyValueRecipientAddCommand(_console.Object, KeyValueTestContext.Create().Object, _api.Object, files) { Name = "API", PublicKey = "api.pem" }.OnExecuteAsync();
        var incomplete = await new KeyValueRecipientAddCommand(_console.Object, KeyValueTestContext.Create().Object, _api.Object, files) { Name = "API" }.OnExecuteAsync();
        var disabled = await new KeyValueRecipientDisableCommand(_console.Object, KeyValueTestContext.Create().Object, _api.Object) { Id = "api" }.OnExecuteAsync();
        _console.Confirm(false);
        var kept = await new KeyValueRecipientRemoveCommand(_console.Object, KeyValueTestContext.Create().Object, _api.Object) { Id = "api" }.OnExecuteAsync();
        var removed = await new KeyValueRecipientRemoveCommand(_console.Object, KeyValueTestContext.Create().Object, _api.Object) { Id = "api", Yes = true }.OnExecuteAsync();

        added.ShouldBe(ExitCodes.SUCCESS);
        created!.PublicKey.ShouldStartWith("-----BEGIN PUBLIC KEY-----");
        created.Name.ShouldBe("API");
        _console.Lines.ShouldContain(line => line.Contains("reencrypt"));
        incomplete.ShouldBe(ExitCodes.ERROR_WRONG_INPUT);
        disabled.ShouldBe(ExitCodes.SUCCESS);
        _console.Lines.ShouldContain(line => line.Contains("'api' is disabled"));
        kept.ShouldBe(ExitCodes.WARNING_ABORTED);
        removed.ShouldBe(ExitCodes.SUCCESS);
        _api.Verify(api => api.RemoveRecipientAsync("org1", "proj1", "api"), Times.Once);
    }

    [Fact]
    public async Task Reencrypt_DecryptsWithTheOldKey_AndWritesForTheCurrentRecipients()
    {
        using var old = new TestRecipient("old");
        using var api = new TestRecipient("api");
        var oldDocument = ClientSecretEncryptor.Encrypt("plain", [new ClientEncryptionRecipientKey("old", RsaPublicJwk.FromRsa(old.Rsa))], "org1/proj1/default/db.password");
        var writes = new List<(string Key, KeyValueWrite Write)>();
        _api.Setup(a => a.GetRecipientsAsync("org1", "proj1")).ReturnsAsync([api.Model]);
        _api.Setup(a => a.GetKeyValuesAsync("org1", "proj1", "default", "db.", "Hyok", null, null, null))
            .ReturnsAsync(new KeyValuesResponse { Items = [Summary("db.password", KeyValueSummaryProtection.Hyok), Summary("db.other", KeyValueSummaryProtection.Hyok)] });
        _api.Setup(a => a.GetKeyValueAsync("org1", "proj1", "default", "db.password", true, null)).ReturnsAsync(KeyValueTestContext.Pair("db.password", KeyValueProtection.Hyok, oldDocument, 4));
        _api.Setup(a => a.GetKeyValueAsync("org1", "proj1", "default", "db.other", true, null))
            .ReturnsAsync(KeyValueTestContext.Pair("db.other", KeyValueProtection.Hyok, ClientSecretEncryptor.Encrypt("x", [new ClientEncryptionRecipientKey("api", RsaPublicJwk.FromRsa(api.Rsa))], "org1/proj1/default/db.other")));
        _api.Setup(a => a.SetKeyValueAsync("org1", "proj1", "default", It.IsAny<string>(), It.IsAny<KeyValueWrite>()))
            .Callback<string, string, string, string, KeyValueWrite, CancellationToken>((_, _, _, key, write, _) => writes.Add((key, write)))
            .ReturnsAsync((string _, string _, string _, string key, KeyValueWrite _, CancellationToken _) => KeyValueTestContext.Pair(key, KeyValueProtection.Hyok, null, 5));

        var exitCode = await new KeyValueReencryptCommand(_console.Object, KeyValueTestContext.Create().Object, _api.Object, Mock.Of<IFileSystem>()) { Prefix = "db.", PrivateKeyPath = old.PrivateKeyPem, RecipientId = "old" }.OnExecuteAsync();

        exitCode.ShouldBe(ExitCodes.WARNING_PARTIAL_RESULT, "db.other was not encrypted for 'old'");
        writes.Select(write => write.Key).ShouldBe(["db.password"]);
        writes[0].Write.Protection.ShouldBe(KeyValueWriteProtection.Hyok);
        writes[0].Write.ExpectedVersion.ShouldBe(4);
        api.Decrypt(writes[0].Write.Value).ShouldBe("plain");
        JweDocument.Parse(writes[0].Write.Value).Recipients.Select(recipient => recipient.KeyId).ShouldBe(["api"]);
        _console.Lines.ShouldContain(line => line.Contains("1 value(s) encrypted again"));
        _console.Lines.ShouldContain(line => line.Contains("skipped db.other"));
    }

    [Fact]
    public async Task Audit_PassesTheFilters_AndRejectsUnknownOperations()
    {
        _api.Setup(api => api.GetKeyValueAuditAsync("org1", "proj1", null, "db.password", "Reveal", It.IsAny<DateTimeOffset?>(), null, null))
            .ReturnsAsync(new KeyValueAuditResponse { Items = [new KeyValueAuditEvent { Id = "1", Time = DateTimeOffset.UnixEpoch, Operation = KeyValueAuditEventOperation.Reveal, Actor = new AuditActor { Kind = AuditActorKind.Account, Id = "ada" }, Channel = KeyValueAuditEventChannel.User, View = "default", Key = "db.password", Count = 1 }], Count = 1 });

        var exitCode = await new KeyValueAuditCommand(_console.Object, KeyValueTestContext.Create().Object, _api.Object) { Key = "db.password", Operation = "reveal", From = "2026-10-01" }.OnExecuteAsync();
        var unknown = await new KeyValueAuditCommand(_console.Object, KeyValueTestContext.Create().Object, _api.Object) { Operation = "peek" }.OnExecuteAsync();
        var badTime = await new KeyValueAuditCommand(_console.Object, KeyValueTestContext.Create().Object, _api.Object) { From = "yesterday" }.OnExecuteAsync();

        exitCode.ShouldBe(ExitCodes.SUCCESS);
        unknown.ShouldBe(ExitCodes.ERROR_WRONG_INPUT);
        badTime.ShouldBe(ExitCodes.ERROR_WRONG_INPUT);
        _api.Verify(api => api.GetKeyValueAuditAsync("org1", "proj1", null, "db.password", "Reveal", new DateTimeOffset(2026, 10, 1, 0, 0, 0, TimeSpan.Zero), null, null), Times.Once);
    }

    [Fact]
    public async Task Usage_PassesTheDays_AndWritesTheTotals()
    {
        _api.Setup(api => api.GetKeyValueUsageAsync("org1", "proj1", "2026-09-01", "2026-09-30"))
            .ReturnsAsync(new KeyValueUsageReport
            {
                From = new DateTimeOffset(2026, 9, 1, 0, 0, 0, TimeSpan.Zero),
                To = new DateTimeOffset(2026, 9, 30, 0, 0, 0, TimeSpan.Zero),
                Totals = new Dictionary<string, double> { ["keys.standard"] = 12.5, ["reads.api"] = 300 },
                EstimatedCharges = new Dictionary<string, double> { ["keys.standard"] = 1.25 },
                Days = [],
            });

        var exitCode = await new KeyValueUsageCommand(_console.Object, KeyValueTestContext.Create().Object, _api.Object) { From = "2026-09-01", To = "2026-09-30" }.OnExecuteAsync();
        var badDay = await new KeyValueUsageCommand(_console.Object, KeyValueTestContext.Create().Object, _api.Object) { From = "September" }.OnExecuteAsync();

        exitCode.ShouldBe(ExitCodes.SUCCESS);
        _console.Lines.ShouldContain(line => line.Contains("2026-09-01 to 2026-09-30"));
        badDay.ShouldBe(ExitCodes.ERROR_WRONG_INPUT);
    }

    // A policy as the current API answers it: RequireMtlsForSecretDelivery follows from the chosen machines.
    private static KeyValuePolicy Policy(long version, params SecretDeliveryKinds[] kinds) => new()
    {
        Version = version,
        SecretDeliveryKinds = kinds,
        RequireMtlsForSecretDelivery = kinds.Length > 0,
    };

    private static KeyValueSummary Summary(string key, KeyValueSummaryProtection protection) => new()
    {
        Key = key,
        Protection = protection,
        Version = 1,
        Modified = new AuditStamp { At = DateTimeOffset.UnixEpoch, By = new AuditActor { Kind = AuditActorKind.Account, Id = "a" } },
    };

    private void SetupPolicySet(Action<KeyValuePolicyUpdate> capture, Func<KeyValuePolicyUpdate, KeyValuePolicy> answer)
    {
        _api.Setup(api => api.SetKeyValuePolicyAsync("org1", "proj1", It.IsAny<KeyValuePolicyUpdate>()))
            .Callback<string, string, KeyValuePolicyUpdate, CancellationToken>((_, _, update, _) => capture(update))
            .ReturnsAsync((string _, string _, KeyValuePolicyUpdate update, CancellationToken _) => answer(update));
    }

    private Task<int> PolicySet(string[]? secretsFor, string? requireMtls = null)
    {
        return new KeyValuePolicySetCommand(_console.Object, KeyValueTestContext.Create().Object, _api.Object) { SecretsFor = secretsFor, RequireMtls = requireMtls }.OnExecuteAsync();
    }
}
