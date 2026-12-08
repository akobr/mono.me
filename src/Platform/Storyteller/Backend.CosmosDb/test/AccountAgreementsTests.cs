#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Accessing.Model;
using _42.Platform.Storyteller.Entities.Access;
using FluentAssertions;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

using Permission = _42.Platform.Storyteller.Accessing.Model.Permission;

namespace _42.Platform.Storyteller.Backend.CosmosDb.UnitTests;

// The record of the agreements on the account (spec 424-279, sections 2 to 5): stored with a new account, kept by every
// other writer of the account, appended by AcceptAgreementsAsync, which tells the Owners of the account's organizations.
// The capacity of each acceptance, business or private person, and the age (spec 424-357, sections 1, 2 and 7).
public class AccountAgreementsTests(Startup startup)
    : BaseTestsClass(startup)
{
    // one organization for the whole class, every test works in its own project
    private const string Organization = "agr-tests";
    private const string OwnerId = "agr-tests-owner";

    private static readonly DateTimeOffset Start = new(2026, 12, 1, 9, 30, 0, TimeSpan.Zero);
    private static readonly AccessCaller Owner = AccessCaller.Account(OwnerId, "Owner");

    private readonly TestClock _clock = new() { Now = Start };

    private IAccessService Access => Context.Services.GetRequiredService<IAccessService>();

    private IContainerRepositoryProvider Repositories => Context.Services.GetRequiredService<IContainerRepositoryProvider>();

    private IOptions<JsonSerializerOptions> SerializerOptions => Context.Services.GetRequiredService<IOptions<JsonSerializerOptions>>();

    private CosmosDbOptions CosmosOptions => Context.Services.GetRequiredService<IOptions<CosmosDbOptions>>().Value;

    // The service under test: the storage of the fixture and the clock of the test.
    private CosmosAccessService Agreements => new(Repositories, SerializerOptions, timeProvider: _clock);

    [Fact]
    public async Task CreateAccount_WithoutAnOrganization_StoresTheAcceptanceAtTheClocksTime()
    {
        var id = NewAccountId();

        var account = await Agreements.CreateAccountAsync(
            NewAccount(id) with { Agreement = Acceptance("0.1", "0.1", AgreementAcceptancePaths.Exhibition) with { AgeConfirmed = true } },
            AccessCaller.Account(id));

        var expected = Accepted("0.1", "0.1", Start, AgreementAcceptancePaths.Exhibition) with { AgeConfirmed = true };
        account.Agreements.Should().Equal(expected);
        account.SignedUpAs.Should().Be(AgreementSignUps.Business);
        account.AccessMap.Should().BeEmpty();
        (await Access.GetAccountAsync(id))!.Agreements.Should().Equal(expected);

        var stored = (await ReadDocumentAsync(id)).GetProperty("Agreements");
        stored.GetArrayLength().Should().Be(1);
        stored[0].GetProperty("CustomerLicenseVersion").GetString().Should().Be("0.1");
        stored[0].GetProperty("DataProcessingVersion").GetString().Should().Be("0.1");
        stored[0].GetProperty("AcceptedAt").GetDateTimeOffset().Should().Be(Start);
        stored[0].GetProperty("Path").GetString().Should().Be("Exhibition");
        stored[0].GetProperty("SignedUpAs").GetString().Should().Be("Business");
        stored[0].GetProperty("AgeConfirmed").GetBoolean().Should().BeTrue();
    }

    // A private person accepts the CLA only: no DPA version is stored, and the account is a private person's. A sign-up
    // tells nobody, as a business one.
    [Fact]
    public async Task CreateAccount_PrivatePerson_StoresTheAcceptanceWithoutADpaVersion()
    {
        var id = NewAccountId();
        var organization = NewOrganizationName();

        var account = await Agreements.CreateAccountAsync(
            NewAccount(id) with { Organization = organization, Project = "base", Agreement = ConsumerAcceptance("0.1", AgreementAcceptancePaths.Organization) with { AgeConfirmed = true } },
            AccessCaller.Account(id));

        var expected = Accepted("0.1", null, Start, AgreementAcceptancePaths.Organization, AgreementSignUps.Consumer) with { AgeConfirmed = true };
        account.Agreements.Should().Equal(expected);
        account.SignedUpAs.Should().Be(AgreementSignUps.Consumer);
        var read = await Access.GetAccountAsync(id);
        read!.Agreements.Should().Equal(expected);
        read.SignedUpAs.Should().Be(AgreementSignUps.Consumer);

        var stored = (await ReadDocumentAsync(id)).GetProperty("Agreements");
        stored.GetArrayLength().Should().Be(1);
        stored[0].TryGetProperty("DataProcessingVersion", out _).Should().BeFalse("null is not written");
        stored[0].GetProperty("SignedUpAs").GetString().Should().Be("Consumer");
        stored[0].GetProperty("AgeConfirmed").GetBoolean().Should().BeTrue();
        (await ReadNoticesAsync(id)).Should().BeEmpty();
    }

    // The account is still created in the one batch of its access points and their records, with nothing more.
    [Fact]
    public async Task CreateAccount_WithAnOrganization_StoresTheAcceptanceInTheBatchOfItsAccessPoints()
    {
        var id = NewAccountId();
        var organization = NewOrganizationName();
        var storage = new InterceptedRepositoryProvider(Repositories);
        var access = new CosmosAccessService(storage, SerializerOptions, timeProvider: _clock);

        var account = await access.CreateAccountAsync(
            NewAccount(id) with { Organization = organization, Project = "base", Agreement = Acceptance("0.1", "0.2", AgreementAcceptancePaths.Organization) },
            AccessCaller.Account(id));

        var expected = Accepted("0.1", "0.2", Start, AgreementAcceptancePaths.Organization);
        account.Agreements.Should().Equal(expected);
        account.AccessMap.Should().Contain(organization, AccountRole.Owner).And.Contain($"{organization}.base", AccountRole.Owner);
        (await Access.GetAccountAsync(id))!.Agreements.Should().Equal(expected);
        storage.CoreInterceptor.Batches.Should().ContainSingle()
            .Which.Operations.Should().HaveCount(5, "both access points, their records and the account")
            .And.Contain(new RecordedOperation(BatchOperationKind.Create, id, null));
    }

    [Fact]
    public async Task CreateAccount_WithoutAnAcceptance_StoresNoRecord()
    {
        var id = NewAccountId();

        var account = await Agreements.CreateAccountAsync(NewAccount(id), AccessCaller.System);

        account.Agreements.Should().BeEmpty();
        account.SignedUpAs.Should().BeNull();
        (await ReadDocumentAsync(id)).TryGetProperty("Agreements", out _).Should().BeFalse("null is not written");
        var read = await Access.GetAccountAsync(id);
        read!.Agreements.Should().BeEmpty();
        read.SignedUpAs.Should().BeNull();
    }

    [Fact]
    public async Task AnAccountStoredBeforeTheRecord_ReadsWithNone()
    {
        var pointKey = await CreateProjectAsync();
        var id = await CreateOldAccountAsync(pointKey, AccountRole.Contributor);

        var account = await Access.GetAccountAsync(id);

        account!.Agreements.Should().BeEmpty();
        account.SignedUpAs.Should().BeNull();
        account.AccessMap.Should().Contain(pointKey, AccountRole.Contributor);
        (await Access.GetAccountRoleAsync(id, pointKey)).Should().Be(AccountRole.Contributor);
    }

    // An entry another version wrote, or a damaged one, never fails the read; the account shows only complete entries.
    [Fact]
    public async Task AnIncompleteEntry_IsLeftOutOfTheAccount()
    {
        var id = NewAccountId();
        await CreateRawAccountAsync(
            id,
            """
            "Agreements": [
              { "CustomerLicenseVersion": "0.1", "AcceptedAt": "2026-11-30T10:00:00+00:00", "Path": "SignIn" },
              null,
              { "CustomerLicenseVersion": "0.1", "DataProcessingVersion": "0.1", "AcceptedAt": "2026-11-30T11:00:00+00:00", "Path": "Elsewhere", "Unknown": 1 }
            ]
            """);

        var account = await Access.GetAccountAsync(id);

        account!.Agreements.Should().Equal(Accepted("0.1", "0.1", new DateTimeOffset(2026, 11, 30, 11, 0, 0, TimeSpan.Zero), "Elsewhere"));
    }

    // An entry written before the question accepted the DPA: it reads as a business one. Without a DPA version, only a
    // private person's entry is complete. The account is what its latest complete entry says.
    [Fact]
    public async Task EntriesWithAndWithoutTheCapacity_ReadAsTheirCapacity()
    {
        var id = NewAccountId();
        await CreateRawAccountAsync(
            id,
            """
            "Agreements": [
              { "CustomerLicenseVersion": "0.1", "DataProcessingVersion": "0.1", "AcceptedAt": "2026-11-30T10:00:00+00:00", "Path": "Organization" },
              { "CustomerLicenseVersion": "0.2", "AcceptedAt": "2026-11-30T11:00:00+00:00", "Path": "SignIn", "SignedUpAs": "Business" },
              { "CustomerLicenseVersion": "0.2", "AcceptedAt": "2026-11-30T12:00:00+00:00", "Path": "SignIn" },
              { "CustomerLicenseVersion": "0.2", "AcceptedAt": "2026-11-30T13:00:00+00:00", "Path": "SignIn", "SignedUpAs": "Consumer", "AgeConfirmed": true }
            ]
            """);

        var account = await Access.GetAccountAsync(id);

        account!.Agreements.Should().Equal(
            Accepted("0.1", "0.1", new DateTimeOffset(2026, 11, 30, 10, 0, 0, TimeSpan.Zero), AgreementAcceptancePaths.Organization),
            Accepted("0.2", null, new DateTimeOffset(2026, 11, 30, 13, 0, 0, TimeSpan.Zero), AgreementAcceptancePaths.SignIn, AgreementSignUps.Consumer) with { AgeConfirmed = true });
        account.Agreements[0].AgeConfirmed.Should().BeNull();
        account.SignedUpAs.Should().Be(AgreementSignUps.Consumer);
    }

    [Fact]
    public async Task AnEntryWrittenBeforeTheQuestion_MakesABusinessAccount()
    {
        var id = NewAccountId();
        await CreateRawAccountAsync(
            id,
            """
            "Agreements": [ { "CustomerLicenseVersion": "0.1", "DataProcessingVersion": "0.1", "AcceptedAt": "2026-11-30T10:00:00+00:00", "Path": "SignIn" } ]
            """);

        var account = await Access.GetAccountAsync(id);

        account!.SignedUpAs.Should().Be(AgreementSignUps.Business);
        account.Agreements.Should().ContainSingle().Which.SignedUpAs.Should().Be(AgreementSignUps.Business);
    }

    [Fact]
    public async Task MembershipChanges_KeepTheRecord()
    {
        var pointKey = await CreateProjectAsync();
        var id = NewAccountId();
        var created = await Agreements.CreateAccountAsync(NewAccount(id) with { Agreement = Acceptance("0.1", "0.1", AgreementAcceptancePaths.Organization) }, AccessCaller.Account(id));

        (await Access.GrantPermissionAsync(Permission(id, pointKey, AccountRole.Contributor), Owner)).Should().BeTrue();
        await ShouldKeepAsync(AccountRole.Contributor);

        await Access.SetMemberRoleAsync(pointKey, id, AccountRole.Reader, Owner);
        await ShouldKeepAsync(AccountRole.Reader);

        await Access.RemoveMemberAsync(pointKey, id, Owner);
        await ShouldKeepAsync(null);

        async Task ShouldKeepAsync(AccountRole? role)
        {
            var account = await Access.GetAccountAsync(id);
            account!.Agreements.Should().Equal(created.Agreements);

            if (role is { } expected)
            {
                account.AccessMap.Should().Contain(pointKey, expected);
            }
            else
            {
                account.AccessMap.Should().NotContainKey(pointKey);
            }
        }
    }

    [Fact]
    public async Task ASecondProjectAndOrganization_KeepTheRecord()
    {
        var id = NewAccountId();
        var organization = NewOrganizationName();
        var other = NewOrganizationName();
        var created = await Agreements.CreateAccountAsync(
            NewAccount(id) with { Organization = organization, Project = "base", Agreement = Acceptance("0.1", "0.1", AgreementAcceptancePaths.Organization) },
            AccessCaller.Account(id));

        await Access.CreateAccessPointAsync(new AccessPointCreate { Organization = organization, Project = "second", OwnerId = id }, AccessCaller.Account(id));
        await Access.CreateAccessPointAsync(new AccessPointCreate { Organization = other, Project = "base", OwnerId = id }, AccessCaller.Account(id));

        var account = await Access.GetAccountAsync(id);
        account!.AccessMap.Should().ContainKeys($"{organization}.second", other, $"{other}.base");
        account.Agreements.Should().Equal(created.Agreements);
    }

    // The join of the exhibition: the account it created, then its membership as a Reader in a write of its own.
    [Fact]
    public async Task TheExhibitionJoin_KeepsTheRecord()
    {
        var pointKey = await CreateProjectAsync();
        var id = NewAccountId();
        var created = await Agreements.CreateAccountAsync(NewAccount(id) with { Agreement = Acceptance("0.1", "0.1", AgreementAcceptancePaths.Exhibition) }, AccessCaller.Account(id));

        await Access.JoinAccessPointAsync(pointKey, id, AccountRole.Reader, AccessCaller.Account(id), "Joined the exhibition.");

        var account = await Access.GetAccountAsync(id);
        account!.AccessMap.Should().Contain(pointKey, AccountRole.Reader);
        account.Agreements.Should().Equal(created.Agreements);
    }

    [Fact]
    public async Task AcceptAgreements_AnAccountStoredBeforeTheRecord_GetsItsFirstEntry()
    {
        var pointKey = await CreateProjectAsync();
        var id = await CreateOldAccountAsync(pointKey, AccountRole.Reader);

        var account = await Agreements.AcceptAgreementsAsync(id, Acceptance("0.1", "0.1", AgreementAcceptancePaths.SignIn), AccessCaller.Account(id));

        var expected = Accepted("0.1", "0.1", Start, AgreementAcceptancePaths.SignIn);
        account.Agreements.Should().Equal(expected);
        account.AccessMap.Should().HaveCount(1).And.Contain(pointKey, AccountRole.Reader);
        account.Name.Should().Be(id);
        (await Access.GetAccountAsync(id)).Should().BeEquivalentTo(account);
    }

    [Fact]
    public async Task AcceptAgreements_NewVersions_AppendsAnEntryAfterTheOldOnes()
    {
        var id = NewAccountId();
        await Agreements.CreateAccountAsync(NewAccount(id) with { Agreement = Acceptance("0.1", "0.1", AgreementAcceptancePaths.Exhibition) }, AccessCaller.Account(id));
        _clock.Now = Start.AddDays(40);

        var account = await Agreements.AcceptAgreementsAsync(id, Acceptance("0.2", "0.1", AgreementAcceptancePaths.SignIn), AccessCaller.Account(id));

        var expected = new[]
        {
            Accepted("0.1", "0.1", Start, AgreementAcceptancePaths.Exhibition),
            Accepted("0.2", "0.1", Start.AddDays(40), AgreementAcceptancePaths.SignIn),
        };
        account.Agreements.Should().Equal(expected);
        (await Access.GetAccountAsync(id))!.Agreements.Should().Equal(expected);
    }

    [Fact]
    public async Task AcceptAgreements_TheSameVersionsAgain_WritesNothing()
    {
        var id = NewAccountId();
        await Agreements.CreateAccountAsync(NewAccount(id), AccessCaller.Account(id));
        var first = await Agreements.AcceptAgreementsAsync(id, Acceptance("0.1", "0.1", AgreementAcceptancePaths.SignIn), AccessCaller.Account(id));
        var eTag = await ReadETagAsync(id);
        _clock.Now = Start.AddHours(1);

        var again = await Agreements.AcceptAgreementsAsync(id, Acceptance("0.1", "0.1", AgreementAcceptancePaths.SignIn), AccessCaller.Account(id));

        again.Should().BeEquivalentTo(first);
        again.Agreements.Should().Equal(Accepted("0.1", "0.1", Start, AgreementAcceptancePaths.SignIn));
        (await ReadETagAsync(id)).Should().Be(eTag);
    }

    // A private person who accepts the same CLA again as a private person writes nothing.
    [Fact]
    public async Task AcceptAgreements_ThePrivatePersonsVersionAgain_WritesNothing()
    {
        var id = NewAccountId();
        var created = await Agreements.CreateAccountAsync(NewAccount(id) with { Agreement = ConsumerAcceptance("0.1", AgreementAcceptancePaths.Exhibition) }, AccessCaller.Account(id));
        var eTag = await ReadETagAsync(id);
        _clock.Now = Start.AddHours(1);

        var again = await Agreements.AcceptAgreementsAsync(id, ConsumerAcceptance("0.1", AgreementAcceptancePaths.SignIn), AccessCaller.Account(id));

        again.Agreements.Should().Equal(created.Agreements);
        again.SignedUpAs.Should().Be(AgreementSignUps.Consumer);
        (await ReadETagAsync(id)).Should().Be(eTag);
    }

    // The capacity is part of what is the same: a private person who accepts the DPA as a business is a new acceptance.
    // The account becomes a business, and the Owner of its organization is told anew: the private person's notice has
    // no DPA version and an id of its own.
    [Fact]
    public async Task AcceptAgreements_SwitchToBusiness_AppendsAnEntryAndANewNotice()
    {
        var id = NewAccountId();
        var organization = NewOrganizationName();
        await Agreements.CreateAccountAsync(
            NewAccount(id) with { Organization = organization, Project = "base", Agreement = ConsumerAcceptance("0.1", AgreementAcceptancePaths.Organization) with { AgeConfirmed = true } },
            AccessCaller.Account(id));
        _clock.Now = Start.AddDays(1);
        var renewed = await Agreements.AcceptAgreementsAsync(id, ConsumerAcceptance("0.2", AgreementAcceptancePaths.SignIn), AccessCaller.Account(id));
        renewed.SignedUpAs.Should().Be(AgreementSignUps.Consumer);
        _clock.Now = Start.AddDays(2);

        var account = await Agreements.AcceptAgreementsAsync(id, Acceptance("0.2", "0.1", AgreementAcceptancePaths.SwitchToBusiness), AccessCaller.Account(id));

        var expected = new[]
        {
            Accepted("0.1", null, Start, AgreementAcceptancePaths.Organization, AgreementSignUps.Consumer) with { AgeConfirmed = true },
            Accepted("0.2", null, Start.AddDays(1), AgreementAcceptancePaths.SignIn, AgreementSignUps.Consumer),
            Accepted("0.2", "0.1", Start.AddDays(2), AgreementAcceptancePaths.SwitchToBusiness),
        };
        account.Agreements.Should().Equal(expected);
        account.SignedUpAs.Should().Be(AgreementSignUps.Business);
        (await Access.GetAccountAsync(id))!.Agreements.Should().Equal(expected);

        var notices = await ReadNoticesAsync(id);
        notices.Select(notice => (notice.Id, notice.CustomerLicenseVersion, notice.DataProcessingVersion, notice.SignedUpAs, notice.NotifiedAt)).Should().BeEquivalentTo(new[]
        {
            (AgreementNoticeEntity.IdOf(organization, id, "0.2", null), "0.2", (string?)null, (string?)AgreementSignUps.Consumer, Start.AddDays(1)),
            (AgreementNoticeEntity.IdOf(organization, id, "0.2", "0.1"), "0.2", (string?)"0.1", (string?)AgreementSignUps.Business, Start.AddDays(2)),
        });
        (await ReadDocumentAsync(AgreementNoticeEntity.IdOf(organization, id, "0.2", null))).TryGetProperty("DataProcessingVersion", out _).Should().BeFalse("null is not written");

        // The same versions as a business again write nothing.
        var eTag = await ReadETagAsync(id);
        (await Agreements.AcceptAgreementsAsync(id, Acceptance("0.2", "0.1", AgreementAcceptancePaths.SignIn), AccessCaller.Account(id))).Agreements.Should().Equal(expected);
        (await ReadETagAsync(id)).Should().Be(eTag);
    }

    // The operator put a business back to a private person by an entry of its own. The person's later switch to business
    // has the versions of the older business entry, and is written all the same: the account becomes a business again.
    [Fact]
    public async Task AcceptAgreements_SwitchToBusinessAfterTheOperatorsSwitchBack_IsWritten()
    {
        var id = NewAccountId();
        await CreateRawAccountAsync(id, """
            "Agreements": [
              { "CustomerLicenseVersion": "0.1", "DataProcessingVersion": "0.1", "AcceptedAt": "2026-11-30T10:00:00+00:00", "Path": "Organization", "SignedUpAs": "Business", "AgeConfirmed": true },
              { "CustomerLicenseVersion": "0.1", "AcceptedAt": "2026-12-01T08:00:00+00:00", "Path": "SignIn", "SignedUpAs": "Consumer" }
            ]
            """);
        (await Access.GetAccountAsync(id))!.SignedUpAs.Should().Be(AgreementSignUps.Consumer);

        var account = await Agreements.AcceptAgreementsAsync(id, Acceptance("0.1", "0.1", AgreementAcceptancePaths.SwitchToBusiness), AccessCaller.Account(id));

        account.SignedUpAs.Should().Be(AgreementSignUps.Business);
        account.Agreements.Should().HaveCount(3);
        account.Agreements[^1].Should().Be(Accepted("0.1", "0.1", Start, AgreementAcceptancePaths.SwitchToBusiness));
        (await Access.GetAccountAsync(id))!.SignedUpAs.Should().Be(AgreementSignUps.Business);
    }

    // A business, or an account that accepted nothing yet, never becomes a private person here: nothing is written and
    // nobody is told, also for versions the account once accepted as a private person.
    [Theory]
    [InlineData("none")]
    [InlineData("business")]
    [InlineData("switched")]
    public async Task AcceptAgreements_PrivatePersonForABusiness_IsRefused(string history)
    {
        var id = NewAccountId();
        var agreement = history switch
        {
            "business" => Acceptance("0.1", "0.1", AgreementAcceptancePaths.Organization),
            "switched" => ConsumerAcceptance("0.1", AgreementAcceptancePaths.Organization),
            _ => null,
        };
        await Agreements.CreateAccountAsync(NewAccount(id) with { Organization = NewOrganizationName(), Project = "base", Agreement = agreement }, AccessCaller.Account(id));

        if (history == "switched")
        {
            await Agreements.AcceptAgreementsAsync(id, Acceptance("0.1", "0.1", AgreementAcceptancePaths.SwitchToBusiness), AccessCaller.Account(id));
        }

        var before = await Access.GetAccountAsync(id);
        var notices = await ReadNoticesAsync(id);
        var eTag = await ReadETagAsync(id);

        var accept = () => Agreements.AcceptAgreementsAsync(id, ConsumerAcceptance("0.1", AgreementAcceptancePaths.SignIn), AccessCaller.Account(id));

        var exception = (await accept.Should().ThrowAsync<ConflictException>()).Which;
        exception.ErrorCode.Should().Be(ErrorCodes.BusinessToConsumerRefused);
        exception.Message.Should().Be("A business account becomes a private person's only through the operator of the platform.");
        (await ReadETagAsync(id)).Should().Be(eTag);
        (await Access.GetAccountAsync(id)).Should().BeEquivalentTo(before);
        (await ReadNoticesAsync(id)).Should().BeEquivalentTo(notices);
    }

    // A switch to business lands between the read of a private person's acceptance and its replace: the retry reads the
    // business account and refuses, so the private person's acceptance never follows the switch.
    [Fact]
    public async Task AcceptAgreements_PrivatePersonWhileASwitchToBusinessLands_IsRefused()
    {
        var id = NewAccountId();
        await Agreements.CreateAccountAsync(NewAccount(id) with { Agreement = ConsumerAcceptance("0.1", AgreementAcceptancePaths.Exhibition) }, AccessCaller.Account(id));
        var interceptor = new ReplaceInterceptor(id, async replace =>
        {
            if (replace == 1)
            {
                await Agreements.AcceptAgreementsAsync(id, Acceptance("0.2", "0.1", AgreementAcceptancePaths.SwitchToBusiness), AccessCaller.Account(id));
            }
        });
        using var client = interceptor.CreateClient(CosmosOptions);

        var accept = () => AgreementsOn(client).AcceptAgreementsAsync(id, ConsumerAcceptance("0.2", AgreementAcceptancePaths.SignIn), AccessCaller.Account(id));

        (await accept.Should().ThrowAsync<ConflictException>()).Which.ErrorCode.Should().Be(ErrorCodes.BusinessToConsumerRefused);
        interceptor.Replaces.Should().Be(1);
        var stored = await Access.GetAccountAsync(id);
        stored!.SignedUpAs.Should().Be(AgreementSignUps.Business);
        stored.Agreements.Select(entry => (entry.CustomerLicenseVersion, entry.DataProcessingVersion, entry.SignedUpAs)).Should().Equal(
            ("0.1", (string?)null, AgreementSignUps.Consumer),
            ("0.2", "0.1", AgreementSignUps.Business));
    }

    // An account that created its organization accepted the current versions with it: the question at the sign-in
    // records nothing and tells nobody.
    [Fact]
    public async Task AcceptAgreements_VersionsAcceptedWithTheOrganization_WritesNothingAndTellsNobody()
    {
        var id = NewAccountId();
        var created = await Agreements.CreateAccountAsync(
            NewAccount(id) with { Organization = NewOrganizationName(), Project = "base", Agreement = Acceptance("0.1", "0.1", AgreementAcceptancePaths.Organization) },
            AccessCaller.Account(id));
        var eTag = await ReadETagAsync(id);

        var account = await Agreements.AcceptAgreementsAsync(id, Acceptance("0.1", "0.1", AgreementAcceptancePaths.SignIn), AccessCaller.Account(id));

        account.Agreements.Should().Equal(created.Agreements);
        (await ReadETagAsync(id)).Should().Be(eTag);
        (await ReadNoticesAsync(id)).Should().BeEmpty();
    }

    // Owner of two organizations: a notice for each. Administrator of an organization and Owner of a project: none.
    [Fact]
    public async Task AcceptAgreements_TellsTheOwnersOfEveryOrganizationTheAccountOwns()
    {
        var pointKey = await CreateProjectAsync();
        var id = NewAccountId();
        var first = NewOrganizationName();
        var second = NewOrganizationName();
        await Access.CreateAccountAsync(NewAccount(id) with { Organization = first, Project = "base" }, AccessCaller.Account(id));
        await Access.CreateAccessPointAsync(new AccessPointCreate { Organization = second, Project = "base", OwnerId = id }, AccessCaller.Account(id));
        await Access.GrantPermissionAsync(Permission(id, Organization, AccountRole.Administrator), Owner);
        await Access.GrantPermissionAsync(Permission(id, pointKey, AccountRole.Owner), Owner);
        _clock.Now = Start.AddDays(1);

        await Agreements.AcceptAgreementsAsync(
            id,
            Acceptance("0.2", "0.3", AgreementAcceptancePaths.SignIn) with { CustomerLicenseEffectiveFrom = new DateOnly(2027, 1, 15) },
            AccessCaller.Account(id));

        var notices = await ReadNoticesAsync(id);
        notices.Select(notice => notice.Organization).Should().BeEquivalentTo(first, second);
        notices.Should().AllSatisfy(notice =>
        {
            notice.Id.Should().Be(AgreementNoticeEntity.IdOf(notice.Organization, id, "0.2", "0.3"));
            notice.AccountId.Should().Be(id);
            notice.CustomerLicenseVersion.Should().Be("0.2");
            notice.DataProcessingVersion.Should().Be("0.3");
            notice.SignedUpAs.Should().Be(AgreementSignUps.Business);
            notice.NotifiedAt.Should().Be(Start.AddDays(1));
            notice.CustomerLicenseEffectiveFrom.Should().Be("2027-01-15");
            notice.DataProcessingEffectiveFrom.Should().BeNull();
        });

        var document = await ReadDocumentAsync(AgreementNoticeEntity.IdOf(first, id, "0.2", "0.3"));
        document.GetProperty("PartitionKey").GetString().Should().Be("access");
        document.GetProperty("Organization").GetString().Should().Be(first);
        document.TryGetProperty("DataProcessingEffectiveFrom", out _).Should().BeFalse("null is not written");
    }

    // Every replace fails: nothing is recorded, but the Owner was told, and that first notice stays when the acceptance
    // succeeds later.
    [Fact]
    public async Task AcceptAgreements_EveryReplaceFails_ThrowsConflictAndTheFirstNoticeStays()
    {
        var id = NewAccountId();
        var organization = NewOrganizationName();
        await Access.CreateAccountAsync(NewAccount(id) with { Organization = organization, Project = "base" }, AccessCaller.Account(id));
        var storage = new InterceptedRepositoryProvider(Repositories);
        var access = new CosmosAccessService(storage, SerializerOptions, timeProvider: _clock);
        storage.CoreInterceptor.BeforeBatch = _ => Task.FromResult<HttpStatusCode?>(HttpStatusCode.PreconditionFailed);

        var accept = () => access.AcceptAgreementsAsync(id, Acceptance("0.1", "0.1", AgreementAcceptancePaths.SignIn), AccessCaller.Account(id));

        (await accept.Should().ThrowAsync<ConflictException>()).Which.ErrorCode.Should().Be(ErrorCodes.Conflict);
        storage.CoreInterceptor.Batches.Should().HaveCount(2).And.AllSatisfy(batch =>
            batch.Operations.Should().ContainSingle().Which.Should().Match<RecordedOperation>(operation =>
                operation.Kind == BatchOperationKind.Replace && operation.Id == id && operation.IfMatchEtag != null));
        (await Access.GetAccountAsync(id))!.Agreements.Should().BeEmpty();
        (await ReadNoticesAsync(id)).Should().ContainSingle().Which.NotifiedAt.Should().Be(Start);

        _clock.Now = Start.AddMinutes(5);
        var account = await Agreements.AcceptAgreementsAsync(id, Acceptance("0.1", "0.1", AgreementAcceptancePaths.SignIn), AccessCaller.Account(id));

        account.Agreements.Should().Equal(Accepted("0.1", "0.1", Start.AddMinutes(5), AgreementAcceptancePaths.SignIn));
        (await ReadNoticesAsync(id)).Should().ContainSingle().Which.NotifiedAt.Should().Be(Start);
    }

    // A membership changes the account between the read and the replace: the retry reads it, and both land.
    [Fact]
    public async Task AcceptAgreements_MembershipChangedBeforeTheReplace_RetriesAndKeepsBoth()
    {
        var pointKey = await CreateProjectAsync();
        var id = await CreateOldAccountAsync();
        var interceptor = new ReplaceInterceptor(id, async replace =>
        {
            if (replace == 1)
            {
                await Access.GrantPermissionAsync(Permission(id, pointKey, AccountRole.Reader), Owner);
            }
        });
        using var client = interceptor.CreateClient(CosmosOptions);

        var account = await AgreementsOn(client).AcceptAgreementsAsync(id, Acceptance("0.1", "0.1", AgreementAcceptancePaths.SignIn), AccessCaller.Account(id));

        interceptor.Replaces.Should().Be(2);
        account.AccessMap.Should().Contain(pointKey, AccountRole.Reader);
        account.Agreements.Should().Equal(Accepted("0.1", "0.1", Start, AgreementAcceptancePaths.SignIn));
        (await Access.GetAccountAsync(id)).Should().BeEquivalentTo(account);
    }

    // The same acceptance lands concurrently before the last replace (a second tab): the account has it, so the call
    // answers with the account, not with Conflict.
    [Fact]
    public async Task AcceptAgreements_SameAcceptanceLandsBeforeTheLastReplace_ReturnsTheAccount()
    {
        var pointKey = await CreateProjectAsync();
        var id = await CreateOldAccountAsync();
        var interceptor = new ReplaceInterceptor(id, async replace =>
        {
            if (replace == 1)
            {
                await Access.GrantPermissionAsync(Permission(id, pointKey, AccountRole.Reader), Owner);
            }
            else
            {
                await Agreements.AcceptAgreementsAsync(id, Acceptance("0.1", "0.1", AgreementAcceptancePaths.SignIn), AccessCaller.Account(id));
            }
        });
        using var client = interceptor.CreateClient(CosmosOptions);

        var account = await AgreementsOn(client).AcceptAgreementsAsync(id, Acceptance("0.1", "0.1", AgreementAcceptancePaths.SignIn), AccessCaller.Account(id));

        interceptor.Replaces.Should().Be(2);
        account.Agreements.Should().Equal(Accepted("0.1", "0.1", Start, AgreementAcceptancePaths.SignIn));
        (await Access.GetAccountAsync(id)).Should().BeEquivalentTo(account);
    }

    [Fact]
    public async Task AcceptAgreements_MembershipChangedBeforeEveryReplace_ThrowsConflict()
    {
        var pointKey = await CreateProjectAsync();
        var id = await CreateOldAccountAsync();
        var interceptor = new ReplaceInterceptor(id, replace =>
            Access.GrantPermissionAsync(Permission(id, pointKey, replace == 1 ? AccountRole.Reader : AccountRole.Contributor), Owner));
        using var client = interceptor.CreateClient(CosmosOptions);

        var accept = () => AgreementsOn(client).AcceptAgreementsAsync(id, Acceptance("0.1", "0.1", AgreementAcceptancePaths.SignIn), AccessCaller.Account(id));

        (await accept.Should().ThrowAsync<ConflictException>()).Which.ErrorCode.Should().Be(ErrorCodes.Conflict);
        interceptor.Replaces.Should().Be(2);
        var stored = await Access.GetAccountAsync(id);
        stored!.AccessMap.Should().Contain(pointKey, AccountRole.Contributor);
        stored.Agreements.Should().BeEmpty();
    }

    [Fact]
    public async Task AcceptAgreements_MissingAccount_ThrowsNotFound()
    {
        var id = NewAccountId();

        var accept = () => Agreements.AcceptAgreementsAsync(id, Acceptance("0.1", "0.1", AgreementAcceptancePaths.SignIn), AccessCaller.Account(id));

        await accept.Should().ThrowAsync<NotFoundException>();
        (await ReadNoticesAsync(id)).Should().BeEmpty();
    }

    // A business customer's acceptance of both agreements.
    private static AgreementAcceptanceCreate Acceptance(string customerLicense, string dataProcessing, string path) => new()
    {
        CustomerLicenseVersion = customerLicense,
        DataProcessingVersion = dataProcessing,
        Path = path,
        SignedUpAs = AgreementSignUps.Business,
    };

    // A private person's acceptance of the CLA.
    private static AgreementAcceptanceCreate ConsumerAcceptance(string customerLicense, string path) => new()
    {
        CustomerLicenseVersion = customerLicense,
        Path = path,
        SignedUpAs = AgreementSignUps.Consumer,
    };

    private static AgreementAcceptance Accepted(string customerLicense, string? dataProcessing, DateTimeOffset at, string path, string signedUpAs = AgreementSignUps.Business) => new()
    {
        CustomerLicenseVersion = customerLicense,
        DataProcessingVersion = dataProcessing,
        AcceptedAt = at,
        Path = path,
        SignedUpAs = signedUpAs,
    };

    private static AccountCreate NewAccount(string id) => new()
    {
        IdentityId = id,
        UserName = $"{id}@example.com",
        Name = id,
    };

    private static Permission Permission(string accountId, string pointKey, AccountRole role) => new()
    {
        CreatedById = OwnerId,
        AccountId = accountId,
        AccessPointKey = pointKey,
        Role = role,
    };

    private static string NewAccountId() => $"acc-{Guid.NewGuid():N}";

    private static string NewOrganizationName() => $"o-{Guid.NewGuid():N}"[..14];

    private static string NewProjectName() => $"p-{Guid.NewGuid():N}"[..14];

    // The service on a client of its own, for example one with a ReplaceInterceptor.
    private CosmosAccessService AgreementsOn(CosmosClient client)
    {
        return new CosmosAccessService(new ContainerRepositoryProvider(new FixedClientProvider(client)), SerializerOptions, timeProvider: _clock);
    }

    private async Task<string> CreateProjectAsync()
    {
        if (await Access.GetAccountAsync(OwnerId) is null)
        {
            await Access.CreateAccountAsync(
                new AccountCreate
                {
                    IdentityId = OwnerId,
                    UserName = "agr-owner@example.com",
                    Name = "Owner",
                    Organization = Organization,
                    Project = "base",
                },
                AccessCaller.System);
        }

        var point = await Access.CreateAccessPointAsync(new AccessPointCreate { Organization = Organization, Project = NewProjectName(), OwnerId = OwnerId }, Owner);
        return point.Key;
    }

    // An account as it was stored before the record existed: no Agreements member at all. With a role, it is also a
    // member of the access point.
    private async Task<string> CreateOldAccountAsync(string? pointKey = null, AccountRole role = AccountRole.None)
    {
        var id = NewAccountId();
        await CreateRawAccountAsync(id);

        if (pointKey is not null)
        {
            await Access.GrantPermissionAsync(Permission(id, pointKey, role), Owner);
        }

        return id;
    }

    // The account as raw JSON, so it holds exactly what the test writes.
    private async Task CreateRawAccountAsync(string id, string? members = null)
    {
        var json = $$"""{ "PartitionKey": "access", "id": "{{id}}", "UserName": "{{id}}@example.com", "Name": "{{id}}", "AccessMap": {}{{(members is null ? string.Empty : $", {members}")}} }""";
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));
        using var response = await Repositories.GetCore().Container.CreateItemStreamAsync(stream, new PartitionKey("access"));
        response.EnsureSuccessStatusCode();
    }

    private async Task<IReadOnlyList<AgreementNoticeEntity>> ReadNoticesAsync(string accountId)
    {
        var query = new QueryDefinition("SELECT * FROM c WHERE STARTSWITH(c.id, @prefix) AND c.AccountId = @account")
            .WithParameter("@prefix", AgreementNoticeEntity.IdPrefix)
            .WithParameter("@account", accountId);
        using var iterator = Repositories.GetCore().Container.GetItemQueryIterator<AgreementNoticeEntity>(
            query,
            requestOptions: new QueryRequestOptions { PartitionKey = new PartitionKey("access") });
        var notices = new List<AgreementNoticeEntity>();

        while (iterator.HasMoreResults)
        {
            notices.AddRange(await iterator.ReadNextAsync());
        }

        return notices;
    }

    // The stored document as written: the Cosmos client leaves out null values.
    private async Task<JsonElement> ReadDocumentAsync(string id)
    {
        using var response = await Repositories.GetCore().Container.ReadItemStreamAsync(id, new PartitionKey("access"));
        response.EnsureSuccessStatusCode();
        using var document = await JsonDocument.ParseAsync(response.Content);
        return document.RootElement.Clone();
    }

    // The same ETag after an operation means nothing wrote the document meanwhile.
    private async Task<string> ReadETagAsync(string id)
    {
        using var response = await Repositories.GetCore().Container.ReadItemStreamAsync(id, new PartitionKey("access"));
        response.EnsureSuccessStatusCode();
        return response.Headers.ETag;
    }

    private sealed class FixedClientProvider(CosmosClient client) : ICosmosClientProvider
    {
        public CosmosClient Client => client;
    }

    private sealed class TestClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; }

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
