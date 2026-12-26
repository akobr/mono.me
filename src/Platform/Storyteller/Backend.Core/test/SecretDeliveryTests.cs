using System.Text.Json;
using System.Text.Json.Serialization;
using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.KeyValues.Policy;
using Newtonsoft.Json;
using JsonSerializer = System.Text.Json.JsonSerializer;

namespace _42.Platform.Storyteller.Backend.Core.UnitTests;

// "Only these machines get secrets" (424-480): the rules of the setting, and the policy that carries it, also as an older
// API stored it and as an older client reads it.
public class SecretDeliveryTests
{
    private const SecretDeliveryKind Certificate = SecretDeliveryKind.Certificate;
    private const SecretDeliveryKind Federated = SecretDeliveryKind.Federated;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    // Each row: what is chosen, and the machine kinds that then get secrets.
    public static TheoryData<SecretDeliveryKind[], MachineCredentialKind[]> Table => new()
    {
        { [], Enum.GetValues<MachineCredentialKind>() },
        { [Certificate], [MachineCredentialKind.Certificate, MachineCredentialKind.CertificateAndApiKey] },
        { [Federated], [MachineCredentialKind.Federated] },
        { [Certificate, Federated], [MachineCredentialKind.Certificate, MachineCredentialKind.CertificateAndApiKey, MachineCredentialKind.Federated] },
    };

    [Theory]
    [MemberData(nameof(Table))]
    public void Accepts_ByTheKindOfTheMachine(SecretDeliveryKind[] chosen, MachineCredentialKind[] accepted)
    {
        Enum.GetValues<MachineCredentialKind>().Where(kind => SecretDelivery.Accepts(chosen, kind)).ShouldBe(accepted);
    }

    // What a request proved: an API key and client credentials prove neither.
    [Theory]
    [InlineData(new SecretDeliveryKind[0], false, false, true)]
    [InlineData(new[] { Certificate }, false, false, false)]
    [InlineData(new[] { Certificate }, true, false, true)]
    [InlineData(new[] { Certificate }, false, true, false)]
    [InlineData(new[] { Federated }, false, false, false)]
    [InlineData(new[] { Federated }, true, false, false)]
    [InlineData(new[] { Federated }, false, true, true)]
    [InlineData(new[] { Certificate, Federated }, false, false, false)]
    [InlineData(new[] { Certificate, Federated }, true, false, true)]
    [InlineData(new[] { Certificate, Federated }, false, true, true)]
    public void Accepts_ByTheProofOfTheRequest(SecretDeliveryKind[] chosen, bool hasCertificate, bool isFederated, bool expected)
    {
        SecretDelivery.Accepts(chosen, hasCertificate, isFederated).ShouldBe(expected);
    }

    [Theory]
    [InlineData(new SecretDeliveryKind[0], new SecretDeliveryKind[0], false)]
    [InlineData(new SecretDeliveryKind[0], new[] { Certificate }, false)]
    [InlineData(new SecretDeliveryKind[0], new[] { Certificate, Federated }, false)]
    [InlineData(new[] { Certificate }, new SecretDeliveryKind[0], true)]
    [InlineData(new[] { Certificate }, new[] { Certificate }, false)]
    [InlineData(new[] { Certificate }, new[] { Federated }, true)]
    [InlineData(new[] { Federated }, new[] { Certificate }, true)]
    [InlineData(new[] { Certificate }, new[] { Certificate, Federated }, true)]
    [InlineData(new[] { Certificate, Federated }, new[] { Certificate }, false)]
    [InlineData(new[] { Certificate, Federated }, new SecretDeliveryKind[0], true)]
    public void Widens_WhenAKindOfMachineGetsSecretsThatDidNot(SecretDeliveryKind[] before, SecretDeliveryKind[] after, bool expected)
    {
        SecretDelivery.Widens(before, after).ShouldBe(expected);
    }

    // What an update asks for: the new member wins, and the old one alone means what an older client was shown.
    [Theory]
    [InlineData(new[] { Certificate }, null, null, null)]
    [InlineData(new SecretDeliveryKind[0], new[] { Federated, Certificate, Federated }, null, new[] { Certificate, Federated })]
    [InlineData(new SecretDeliveryKind[0], new[] { Federated }, true, new[] { Federated })]
    [InlineData(new[] { Certificate }, new SecretDeliveryKind[0], false, new SecretDeliveryKind[0])]
    [InlineData(new[] { Certificate }, new SecretDeliveryKind[0], null, new SecretDeliveryKind[0])]
    [InlineData(new SecretDeliveryKind[0], null, true, new[] { Certificate })]
    [InlineData(new[] { Federated }, null, true, new[] { Federated })]
    [InlineData(new[] { Certificate, Federated }, null, true, new[] { Certificate, Federated })]
    [InlineData(new[] { Certificate, Federated }, null, false, new SecretDeliveryKind[0])]
    public void Requested_FollowsTheUpdate(SecretDeliveryKind[] current, SecretDeliveryKind[]? kinds, bool? requireMtls, SecretDeliveryKind[]? expected)
    {
        var update = new KeyValuePolicyUpdate { SecretDeliveryKinds = kinds, RequireMtlsForSecretDelivery = requireMtls };

        SecretDelivery.Requested(new KeyValuePolicy { SecretDeliveryKinds = current }, update).ShouldBe(expected);
    }

    [Theory]
    [InlineData(new[] { Certificate }, false)]
    [InlineData(new SecretDeliveryKind[0], true)]
    [InlineData(new[] { (SecretDeliveryKind)7 }, null)]
    public void Requested_AContradictionOrAnUnknownKind_IsRefused(SecretDeliveryKind[] kinds, bool? requireMtls)
    {
        var update = new KeyValuePolicyUpdate { SecretDeliveryKinds = kinds, RequireMtlsForSecretDelivery = requireMtls };

        Should.Throw<InvalidInputException>(() => SecretDelivery.Requested(new KeyValuePolicy(), update)).ErrorCode.ShouldBe(ErrorCodes.InvalidSecretDelivery);
    }

    // The deployment's machine kinds first, then the project's: a kind the deployment turns off is never one to enable.
    [Theory]
    [InlineData(new[] { MachineCredentialKind.ApiKey }, new MachineCredentialKind[0], SecretDeliveryAvailability.NotEnabledInProject, SecretDeliveryAvailability.NotEnabledInProject)]
    [InlineData(new[] { MachineCredentialKind.CertificateAndApiKey, MachineCredentialKind.Federated }, new MachineCredentialKind[0], SecretDeliveryAvailability.Available, SecretDeliveryAvailability.Available)]
    [InlineData(new[] { MachineCredentialKind.Certificate, MachineCredentialKind.Federated }, new[] { MachineCredentialKind.Certificate, MachineCredentialKind.CertificateAndApiKey }, SecretDeliveryAvailability.NotOffered, SecretDeliveryAvailability.Available)]
    [InlineData(new[] { MachineCredentialKind.Certificate }, new[] { MachineCredentialKind.Certificate }, SecretDeliveryAvailability.NotEnabledInProject, SecretDeliveryAvailability.NotEnabledInProject)]
    [InlineData(new[] { MachineCredentialKind.ApiKey }, new[] { MachineCredentialKind.Federated }, SecretDeliveryAvailability.NotEnabledInProject, SecretDeliveryAvailability.NotOffered)]
    public void Options_SayWhatCanBeChosenAndWhyNot(
        MachineCredentialKind[] enabled,
        MachineCredentialKind[] turnedOff,
        SecretDeliveryAvailability certificate,
        SecretDeliveryAvailability federated)
    {
        var options = new MachineAuthenticationOptions { DisabledCredentialKinds = [.. turnedOff] };
        var effective = MachineAuthenticationPolicies.Resolve(new MachineAuthenticationPolicy { EnabledCredentialKinds = enabled }, options);

        SecretDelivery.Options(effective, options).ShouldBe(
        [
            new SecretDeliveryOption { Kind = Certificate, Availability = certificate },
            new SecretDeliveryOption { Kind = Federated, Availability = federated },
        ]);
    }

    [Fact]
    public void Policy_ByDefault_GivesSecretsToEveryMachineWithTheScope()
    {
        var policy = KeyValuePolicyDefaults.Create();

        policy.SecretDeliveryKinds.ShouldBeEmpty();
        policy.RequireMtlsForSecretDelivery.ShouldBeFalse();
        policy.SecretDeliveryOptions.ShouldBeNull();
    }

    // A policy an older API stored keeps its meaning without a migration.
    [Theory]
    [InlineData("""{"RequireMtlsForSecretDelivery":true,"Version":4}""", new[] { Certificate })]
    [InlineData("""{"RequireMtlsForSecretDelivery":false,"Version":4}""", new SecretDeliveryKind[0])]
    [InlineData("""{"SecretDeliveryKinds":["Federated"],"RequireMtlsForSecretDelivery":true,"Version":4}""", new[] { Federated })]
    [InlineData("""{"RequireMtlsForSecretDelivery":true,"SecretDeliveryKinds":["Federated"],"Version":4}""", new[] { Federated })]
    [InlineData("""{"RequireMtlsForSecretDelivery":false,"SecretDeliveryKinds":[],"Version":4}""", new SecretDeliveryKind[0])]
    [InlineData("""{"RequireMtlsForSecretDelivery":true,"SecretDeliveryKinds":null,"Version":4}""", new[] { Certificate })]
    public void Policy_Stored_IsReadInAnyShape(string json, SecretDeliveryKind[] expected)
    {
        // Newtonsoft reads the stored policy too: the default serializer of the Cosmos client.
        foreach (var policy in new[] { JsonSerializer.Deserialize<KeyValuePolicy>(json, JsonOptions)!, JsonConvert.DeserializeObject<KeyValuePolicy>(json)! })
        {
            policy.SecretDeliveryKinds.ShouldBe(expected);
            policy.RequireMtlsForSecretDelivery.ShouldBe(expected.Length > 0);
            policy.Version.ShouldBe(4u);
        }
    }

    // The stored levels replace the default ones, and what Newtonsoft writes back is what it read (DbCreator writes the
    // whole access point).
    [Fact]
    public void Policy_ReadAndWrittenByNewtonsoft_KeepsItsLists()
    {
        const string json = """{"AllowedProtections":["Public","Standard","Hsm"],"DefaultSecretProtection":"Hsm","RequireMtlsForSecretDelivery":true,"SecretDeliveryKinds":["Federated"],"Version":4}""";

        var policy = JsonConvert.DeserializeObject<KeyValuePolicy>(json)!;
        var written = JsonConvert.DeserializeObject<KeyValuePolicy>(JsonConvert.SerializeObject(policy))!;

        foreach (var read in new[] { policy, written })
        {
            read.AllowedProtections.ShouldBe([KeyValueProtection.Public, KeyValueProtection.Standard, KeyValueProtection.Hsm]);
            read.SecretDeliveryKinds.ShouldBe([Federated]);
        }

        JsonConvert.DeserializeObject<KeyValuePolicy>("""{"Version":4}""")!.AllowedProtections.ShouldBe([KeyValueProtection.Public, KeyValueProtection.Standard]);
    }

    // An older API and an older client read only the old member: it says "limited" for every choice, so the secrets never
    // open to every machine.
    [Theory]
    [InlineData(new SecretDeliveryKind[0], false)]
    [InlineData(new[] { Certificate }, true)]
    [InlineData(new[] { Federated }, true)]
    [InlineData(new[] { Federated, Certificate }, true)]
    public void Policy_Written_CarriesBothMembersAndRoundTrips(SecretDeliveryKind[] kinds, bool requireMtls)
    {
        var json = JsonSerializer.Serialize(new KeyValuePolicy { SecretDeliveryKinds = kinds }, JsonOptions);

        using var document = JsonDocument.Parse(json);
        document.RootElement.GetProperty("RequireMtlsForSecretDelivery").GetBoolean().ShouldBe(requireMtls);
        document.RootElement.GetProperty("SecretDeliveryKinds").EnumerateArray().Select(kind => kind.GetString()).ShouldBe(kinds.Order().Select(kind => kind.ToString()));
        document.RootElement.TryGetProperty("SecretDeliveryOptions", out _).ShouldBeFalse();
        JsonSerializer.Deserialize<KeyValuePolicy>(json, JsonOptions)!.SecretDeliveryKinds.ShouldBe(kinds.Order());
    }

    // A later change of another member keeps the choice, also of a policy that has only the old member.
    [Fact]
    public void Policy_OfAnOlderApi_KeepsItsMeaningWhenAnotherMemberChanges()
    {
        var stored = JsonSerializer.Deserialize<KeyValuePolicy>("""{"RequireMtlsForSecretDelivery":true,"Version":4}""", JsonOptions)!;
        var changed = stored with { Version = 5 };

        changed.SecretDeliveryKinds.ShouldBe([Certificate]);
        (changed with { SecretDeliveryKinds = [] }).RequireMtlsForSecretDelivery.ShouldBeFalse("the choice wins over the old member");
    }
}
