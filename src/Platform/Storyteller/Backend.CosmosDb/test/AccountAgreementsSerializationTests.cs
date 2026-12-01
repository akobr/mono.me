#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using _42.Platform.Storyteller.Entities.Access;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Xunit;

namespace _42.Platform.Storyteller.Backend.CosmosDb.UnitTests;

// AccountEntity.Agreements through the serializers of the account: System.Text.Json with the options of EntryPoint for
// the point reads, every role check among them, and Newtonsoft as the Cosmos client writes (CosmosClientProvider leaves
// out nulls) and as DbCreator reads. An account written before the record still reads, and null is not written. No
// database: outside the CosmosDb collection.
public class AccountAgreementsSerializationTests
{
    private const string OldAccount = """
        { "PartitionKey": "access", "id": "user-1", "UserName": "ada@example.com", "Name": "Ada", "AccessMap": { "acme": "Owner", "acme.web": "Owner" } }
        """;

    private static readonly DateTimeOffset AcceptedAt = new(2026, 12, 1, 9, 30, 0, TimeSpan.Zero);

    // The settings of the Cosmos client's serializer (CosmosClientProvider: IgnoreNullValues).
    private static readonly JsonSerializerSettings CosmosClientSettings = new() { NullValueHandling = NullValueHandling.Ignore };

    private readonly JsonSerializerOptions _systemOptions;

    public AccountAgreementsSerializationTests()
    {
        var services = new ServiceCollection()
            .AddCosmosDbAnnotations(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>()).Build())
            .BuildServiceProvider();
        _systemOptions = services.GetRequiredService<IOptions<JsonSerializerOptions>>().Value;
    }

    [Fact]
    public void SystemTextJson_AccountWrittenBeforeTheRecord_ReadsWithNone()
    {
        var entity = System.Text.Json.JsonSerializer.Deserialize<AccountEntity>(OldAccount, _systemOptions);

        entity!.Agreements.Should().BeNull();
        var account = entity.ToAccount();
        account.Agreements.Should().BeEmpty();
        account.AccessMap.Should().Contain("acme", AccountRole.Owner).And.Contain("acme.web", AccountRole.Owner);
    }

    [Fact]
    public void Newtonsoft_AccountWrittenBeforeTheRecord_ReadsWithNone()
    {
        var entity = JsonConvert.DeserializeObject<AccountEntity>(OldAccount, CosmosClientSettings);

        entity!.Agreements.Should().BeNull();
        entity.ToAccount().Agreements.Should().BeEmpty();
    }

    [Fact]
    public void Newtonsoft_AccountWithoutTheRecord_LeavesItOut()
    {
        var json = JsonConvert.SerializeObject(Account(agreements: null), CosmosClientSettings);

        JObject.Parse(json).ContainsKey("Agreements").Should().BeFalse();
    }

    [Fact]
    public void Newtonsoft_EntryWithoutAMember_LeavesItOut()
    {
        var json = JsonConvert.SerializeObject(new AgreementAcceptanceEntity { CustomerLicenseVersion = "0.1", DataProcessingVersion = "0.1" }, CosmosClientSettings);

        JObject.Parse(json).Properties().Should().HaveCount(2);
    }

    // Written as the Cosmos client writes, read as a point read reads.
    [Fact]
    public void TheRecord_RoundTripsFromTheWriteToTheRead()
    {
        var entry = new AgreementAcceptanceEntity
        {
            CustomerLicenseVersion = "0.1",
            DataProcessingVersion = "0.2",
            AcceptedAt = AcceptedAt,
            Path = AgreementAcceptancePaths.SignIn,
        };

        var json = JsonConvert.SerializeObject(Account([entry]), CosmosClientSettings);

        var stored = JsonNode.Parse(json)!["Agreements"]!.AsArray().Should().ContainSingle().Which!;
        stored["Path"]!.GetValue<string>().Should().Be("SignIn");
        stored["AcceptedAt"]!.GetValue<string>().Should().Be("2026-12-01T09:30:00+00:00");
        System.Text.Json.JsonSerializer.Deserialize<AccountEntity>(json, _systemOptions)!.ToAccount().Agreements.Should().Equal(new AgreementAcceptance
        {
            CustomerLicenseVersion = "0.1",
            DataProcessingVersion = "0.2",
            AcceptedAt = AcceptedAt,
            Path = AgreementAcceptancePaths.SignIn,
        });
    }

    // DbCreator's merge of a seeded account (Data.SeedAccountAccessAsync) reads the account with the Cosmos client
    // (Newtonsoft), changes its access map and writes it back: the record must come through whole.
    [Fact]
    public void Newtonsoft_ReadThenWrittenBack_KeepsTheRecord()
    {
        var stored = JsonConvert.SerializeObject(
            Account([
                new AgreementAcceptanceEntity { CustomerLicenseVersion = "0.1", DataProcessingVersion = "0.1", AcceptedAt = AcceptedAt, Path = AgreementAcceptancePaths.Organization },
                new AgreementAcceptanceEntity { CustomerLicenseVersion = "0.2", DataProcessingVersion = "0.1", AcceptedAt = AcceptedAt.AddDays(40), Path = AgreementAcceptancePaths.SignIn },
            ]),
            CosmosClientSettings);

        var read = JsonConvert.DeserializeObject<AccountEntity>(stored, CosmosClientSettings)!;
        var merged = read with { AccessMap = new Dictionary<string, AccountRole>(read.AccessMap) { ["acme.docs"] = AccountRole.Reader } };
        var written = JsonConvert.SerializeObject(merged, CosmosClientSettings);

        JToken.DeepEquals(JObject.Parse(written)["Agreements"], JObject.Parse(stored)["Agreements"]).Should().BeTrue();
        System.Text.Json.JsonSerializer.Deserialize<AccountEntity>(written, _systemOptions)!.ToAccount().Agreements
            .Select(entry => (entry.CustomerLicenseVersion, entry.DataProcessingVersion, entry.AcceptedAt, entry.Path))
            .Should().Equal(
                ("0.1", "0.1", AcceptedAt, AgreementAcceptancePaths.Organization),
                ("0.2", "0.1", AcceptedAt.AddDays(40), AgreementAcceptancePaths.SignIn));
    }

    // A path the API doesn't know, a member it doesn't know, a missing member: the account still reads, with the
    // complete entries only.
    [Fact]
    public void SystemTextJson_EntriesOfAnotherVersion_Read()
    {
        var json = """
            { "PartitionKey": "access", "id": "user-1", "UserName": "ada@example.com", "Name": "Ada", "AccessMap": {},
              "Agreements": [
                { "CustomerLicenseVersion": "0.1", "AcceptedAt": "2026-11-30T10:00:00+00:00", "Path": "SignIn" },
                { "CustomerLicenseVersion": "0.1", "DataProcessingVersion": "0.1", "AcceptedAt": "2026-11-30T11:00:00+00:00", "Path": "Elsewhere", "By": { "Id": "x" } }
              ] }
            """;

        var entity = System.Text.Json.JsonSerializer.Deserialize<AccountEntity>(json, _systemOptions);

        entity!.Agreements.Should().HaveCount(2);
        entity.ToAccount().Agreements.Should().Equal(new AgreementAcceptance
        {
            CustomerLicenseVersion = "0.1",
            DataProcessingVersion = "0.1",
            AcceptedAt = new DateTimeOffset(2026, 11, 30, 11, 0, 0, TimeSpan.Zero),
            Path = "Elsewhere",
        });
    }

    // Deterministic, so a retry finds the notice it wrote, and safe for any account id: a prefix, the organization and
    // a hex hash. The line breaks between the parts keep two pairs of versions apart that concatenate the same.
    [Fact]
    public void TheIdOfANotice_IsTheOrganizationAndAHashOfTheAccountAndTheVersions()
    {
        const string accountId = "tenant:object/with?odd#characters";

        var id = AgreementNoticeEntity.IdOf("acme", accountId, "0.1", "0.2");

        id.Should().MatchRegex("^agn\\.acme\\.[0-9a-f]{64}$");
        id.Should().Be(AgreementNoticeEntity.IdOf("acme", accountId, "0.1", "0.2"));
        id.Should().NotBe(AgreementNoticeEntity.IdOf("acme", accountId, "0.2", "0.1"));
        id.Should().NotBe(AgreementNoticeEntity.IdOf("acme", "someone-else", "0.1", "0.2"));
        AgreementNoticeEntity.IdOf("acme", "a", "1.0", "2").Should().NotBe(AgreementNoticeEntity.IdOf("acme", "a", "1.", "02"));
    }

    private static AccountEntity Account(List<AgreementAcceptanceEntity>? agreements) => new()
    {
        Id = "user-1",
        UserName = "ada@example.com",
        Name = "Ada",
        AccessMap = new() { ["acme"] = AccountRole.Owner },
        Agreements = agreements,
    };
}
