using System.Text;
using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Api.Features;
using _42.Platform.Storyteller.KeyValues;
using Microsoft.Extensions.Configuration;

namespace _42.Platform.Storyteller.Api.Functions.UnitTests.Features;

// The section Availability of the API's own configuration: a mistake in it is reported and never makes the document invalid,
// because the sections next to it would then be rolled back too (424-458).
public class AvailabilitySectionTests
{
    private static readonly IReadOnlySet<MachineCredentialKind> Locked = new HashSet<MachineCredentialKind> { MachineCredentialKind.Federated, MachineCredentialKind.ApiKey };

    [Fact]
    public void WithoutTheSection_NothingIsTurnedOff()
    {
        ShouldTurnOff("{}", [], []).Problems.ShouldBeEmpty();
        ShouldTurnOff("""{ "Availability": {} }""", [], []).Problems.ShouldBeEmpty();
        ShouldTurnOff("""{ "Availability": { "MachineKinds": {}, "SecretLevels": {} } }""", [], []).Problems.ShouldBeEmpty();
    }

    [Fact]
    public void OnlyFalse_TurnsOff()
    {
        const string document = """
            {
              "Availability": {
                "MachineKinds": { "ClientCredentials": false, "Certificate": true, "Federated": true },
                "SecretLevels": { "Hyok": false, "Byok": true, "Standard": true }
              }
            }
            """;

        ShouldTurnOff(document, [MachineCredentialKind.ClientCredentials], [KeyValueProtection.Hyok]).Problems.ShouldBeEmpty();
    }

    [Fact]
    public void TheNames_TakeAnyCase()
    {
        ShouldTurnOff("""{ "availability": { "machinekinds": { "clientcredentials": "False" }, "secretlevels": { "HSM": false } } }""", [MachineCredentialKind.ClientCredentials], [KeyValueProtection.Hsm])
            .Problems.ShouldBeEmpty();
    }

    // On the safe side: whoever wrote the name wanted to say something about the feature, and "off" can't do harm that lasts.
    [Theory]
    [InlineData("\"no\"")]
    [InlineData("0")]
    [InlineData("\"\"")]
    [InlineData("null")]
    [InlineData("{ \"Enabled\": true }")]
    public void AValueThatIsNoBoolean_TurnsOffAndIsReported(string value)
    {
        ShouldTurnOff($$"""{ "Availability": { "SecretLevels": { "Byok": {{value}} } } }""", [], [KeyValueProtection.Byok])
            .Problems.ShouldHaveSingleItem().ShouldBe("Availability:SecretLevels:Byok is neither true nor false, so it counts as false.");
    }

    // Numbers and joined names parse as an enum too, but are no names.
    [Theory]
    [InlineData("Vault")]
    [InlineData("3")]
    [InlineData("Hsm,Byok")]
    public void AnUnknownName_IsReportedAndIgnored(string name)
    {
        ShouldTurnOff($$"""{ "Availability": { "SecretLevels": { "{{name}}": false } } }""", [], [])
            .Problems.ShouldHaveSingleItem().ShouldBe($"Availability:SecretLevels:{name} is unknown, so it is ignored; the known names are Public, Standard, Hsm, Byok, Hyok.");
    }

    [Theory]
    [InlineData("MachineKinds", "Federated")]
    [InlineData("MachineKinds", "ApiKey")]
    [InlineData("SecretLevels", "Standard")]
    [InlineData("SecretLevels", "Public")]
    public void WhatThePlatformCannotTurnOff_IsReportedAndIgnored(string part, string name)
    {
        ShouldTurnOff($$"""{ "Availability": { "{{part}}": { "{{name}}": false } } }""", [], [])
            .Problems.ShouldHaveSingleItem().ShouldStartWith($"Availability:{part}:{name} can't be turned off here, so it is ignored");
    }

    // A misspelled or wrongly shaped group turns nothing off, so whoever wrote it has to hear about it.
    [Theory]
    [InlineData("""{ "SecretLevel": { "Hyok": false } }""", "Availability:SecretLevel is unknown, so it is ignored; the known names are MachineKinds, SecretLevels.")]
    [InlineData("""{ "MachineKinds": false }""", "Availability:MachineKinds is not an object, so it is ignored.")]
    [InlineData("\"Hyok\"", "Availability is not an object, so it is ignored.")]
    public void AGroupThatCannotBeUnderstood_IsReportedAndIgnored(string section, string problem)
    {
        ShouldTurnOff($$"""{ "Availability": {{section}} }""", [], []).Problems.ShouldHaveSingleItem().ShouldBe(problem);
    }

    // One mistake does not cost the rest of the section.
    [Fact]
    public void AMistake_LeavesTheRest()
    {
        const string document = """
            {
              "Availability": {
                "MachineKinds": { "Federated": false, "Unknown": false, "Certificate": false },
                "SecretLevels": [ "Hyok" ]
              }
            }
            """;

        ShouldTurnOff(document, [MachineCredentialKind.Certificate], []).Problems.Count.ShouldBe(3);
    }

    private static AvailabilitySection ShouldTurnOff(string document, MachineCredentialKind[] kinds, KeyValueProtection[] levels)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(document));
        var section = AvailabilitySection.Read(new ConfigurationBuilder().AddJsonStream(stream).Build(), Locked);

        section.MachineKinds.ShouldBe(kinds);
        section.SecretLevels.ShouldBe(levels);
        return section;
    }
}
