using Newtonsoft.Json;

namespace _42.Platform.Storyteller.Sdk.UnitTests;

public class SecretDeliveryTests
{
    [Theory]
    [InlineData("""{ "SecretDeliveryKinds": [], "RequireMtlsForSecretDelivery": false }""", new SecretDeliveryKinds[0])]
    [InlineData("""{ "SecretDeliveryKinds": ["Federated"], "RequireMtlsForSecretDelivery": true }""", new[] { SecretDeliveryKinds.Federated })]
    [InlineData("""{ "SecretDeliveryKinds": ["Certificate", "Federated"], "RequireMtlsForSecretDelivery": true }""", new[] { SecretDeliveryKinds.Certificate, SecretDeliveryKinds.Federated })]
    [InlineData("""{ "RequireMtlsForSecretDelivery": true }""", new[] { SecretDeliveryKinds.Certificate })]
    [InlineData("""{ "RequireMtlsForSecretDelivery": false }""", new SecretDeliveryKinds[0])]
    public void Of_ReadsTheChosenMachines_AlsoOfAnOlderApi(string json, SecretDeliveryKinds[] expected)
    {
        var policy = JsonConvert.DeserializeObject<KeyValuePolicy>(json)!;

        SecretDelivery.Of(policy).ShouldBe(expected);
    }

    // Version 0 is a project without a stored policy; an API that knows the choice always answers it.
    [Theory]
    [InlineData("""{ "RequireMtlsForSecretDelivery": true, "Version": 0 }""", true)]
    [InlineData("""{ "RequireMtlsForSecretDelivery": true, "Version": 1 }""", false)]
    [InlineData("""{ "SecretDeliveryKinds": ["Certificate"], "RequireMtlsForSecretDelivery": true, "Version": 1 }""", false)]
    [InlineData("""{ "SecretDeliveryKinds": [], "RequireMtlsForSecretDelivery": false, "Version": 0 }""", false)]
    public void IsNotStored_WhenAnOlderApiAnswersAPolicyThatWasNeverSaved(string json, bool expected)
    {
        SecretDelivery.IsNotStored(JsonConvert.DeserializeObject<KeyValuePolicy>(json)!).ShouldBe(expected);
    }

    // The table of the setting: per choice, which credential kinds get secrets.
    [Theory]
    [InlineData(new SecretDeliveryKinds[0], "ApiKey,Certificate,CertificateAndApiKey,ClientCredentials,Federated")]
    [InlineData(new[] { SecretDeliveryKinds.Certificate }, "Certificate,CertificateAndApiKey")]
    [InlineData(new[] { SecretDeliveryKinds.Federated }, "Federated")]
    [InlineData(new[] { SecretDeliveryKinds.Certificate, SecretDeliveryKinds.Federated }, "Certificate,CertificateAndApiKey,Federated")]
    public void Accepts_FollowsTheTable(SecretDeliveryKinds[] kinds, string expected)
    {
        var accepted = Enum.GetNames<MachineCredentialKind>().Where(kind => SecretDelivery.Accepts(kinds, kind));

        string.Join(',', accepted.Order(StringComparer.Ordinal)).ShouldBe(expected);
    }

    [Fact]
    public void WithoutCredentialKind_NamesTheChoicesNoMachineCanMeet()
    {
        SecretDeliveryKinds[] both = [SecretDeliveryKinds.Certificate, SecretDeliveryKinds.Federated];

        SecretDelivery.WithoutCredentialKind(both, ["ApiKey", "Federated"]).ShouldBe([SecretDeliveryKinds.Certificate]);
        SecretDelivery.WithoutCredentialKind(both, ["CertificateAndApiKey", "Federated"]).ShouldBeEmpty();
        SecretDelivery.WithoutCredentialKind(both, []).ShouldBe(both);
        SecretDelivery.WithoutCredentialKind([], []).ShouldBeEmpty();
    }

    [Fact]
    public void Describe_NamesTheMachinesAsTheApiDoes()
    {
        SecretDelivery.Describe([]).ShouldBe("every machine whose scopes allow it");
        SecretDelivery.Describe([SecretDeliveryKinds.Federated]).ShouldBe("federated machines");
        SecretDelivery.Describe([SecretDeliveryKinds.Federated, SecretDeliveryKinds.Certificate]).ShouldBe("machines with a certificate and federated machines");
    }
}
