#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text.Json;
using System.Threading.Tasks;
using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Accessing.Model;
using _42.Platform.Storyteller.Deleting;
using _42.Platform.Storyteller.Entities.Access;
using FluentAssertions;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Newtonsoft.Json.Linq;
using Xunit;

namespace _42.Platform.Storyteller.Backend.CosmosDb.UnitTests;

// The write consents and their requests in core "access" (424-335): a client app asks, only its person approves, and a
// consent lets one app write for one account in one project until its end. The service checks no role; its callers do.
public class CosmosWriteConsentServiceTests(Startup startup)
    : BaseTestsClass(startup)
{
    // one organization for the whole class; every test works in its own project, for an account of its own
    private const string Organization = "wcn-tests";
    private const string OwnerId = "wcn-tests-owner";
    private const string ClientId = "client_assistant";

    private readonly TestClock _clock = new() { Now = new DateTimeOffset(2026, 12, 28, 12, 0, 0, TimeSpan.Zero) };

    // A client id may be a URL, whose characters no document id can hold, and up to 256 characters long.
    public static TheoryData<string> ClientIds => new()
    {
        "https://claude.ai/oauth/mcp-oauth-client-metadata?v=1#a",
        new string('x', 256),
    };

    private IAccessService Access => Context.Services.GetRequiredService<IAccessService>();

    private IContainerRepositoryProvider Repositories => Context.Services.GetRequiredService<IContainerRepositoryProvider>();

    private Container Core => Repositories.GetCore().Container;

    private CosmosWriteConsentService Consents => CreateService(Repositories);

    [Fact]
    public async Task Request_Again_KeepsTheCode_AndStartsItsTimeAnew()
    {
        var party = await NewPartyAsync();
        var first = await Consents.RequestAsync(party);
        _clock.Now = _clock.Now.AddMinutes(10);

        var second = await Consents.RequestAsync(party);

        second.Code.Should().Be(first.Code, "the person may still have the link of the first answer");
        second.ExpiresAt.Should().Be(_clock.Now.AddMinutes(15));
        (await Consents.FindRequestAsync(party.AccountId, first.Code)).Should().Be(second);
    }

    // An assistant calls its tools in parallel: the second call finds no request, and the first one stores its own before
    // the second writes.
    [Fact]
    public async Task Request_TwiceAtOnce_AnswersOneCode()
    {
        var party = await NewPartyAsync();
        var storage = new InterceptedRepositoryProvider(Repositories);
        WriteConsentRequest? first = null;
        storage.CoreInterceptor.AfterRead = async _ => first ??= await Consents.RequestAsync(party);

        var second = await CreateService(storage).RequestAsync(party);

        storage.CoreInterceptor.PointReads.Should().HaveCount(2, "the second call lost and read again");
        second.Should().Be(first);
        (await Consents.FindRequestAsync(party.AccountId, second.Code)).Should().Be(second);
    }

    [Fact]
    public async Task Request_AfterTheEndOfTheFormerOne_GetsANewCode()
    {
        var party = await NewPartyAsync();
        var first = await Consents.RequestAsync(party);
        _clock.Now = first.ExpiresAt;

        var second = await Consents.RequestAsync(party);

        second.Code.Should().NotBe(first.Code);
        (await Consents.FindRequestAsync(party.AccountId, first.Code)).Should().BeNull();
        (await Consents.FindRequestAsync(party.AccountId, second.Code)).Should().Be(second);
    }

    [Fact]
    public async Task Request_OfTwoApps_AreTwoRequests_AndAnApprovalIsForOne()
    {
        var party = await NewPartyAsync();
        var otherApp = party with { ClientId = "client_other" };
        var request = await Consents.RequestAsync(party);
        var otherRequest = await Consents.RequestAsync(otherApp);

        otherRequest.Code.Should().NotBe(request.Code);
        (await Consents.FindRequestAsync(party.AccountId, otherRequest.Code))!.Party.Should().Be(otherApp);

        (await ApproveAsync(party, request.Code))!.Party.Should().Be(party);

        (await Consents.FindConsentAsync(otherApp)).Should().BeNull();
        (await Consents.FindRequestAsync(party.AccountId, otherRequest.Code)).Should().Be(otherRequest, "it still waits");
    }

    [Fact]
    public async Task FindRequest_FindsACodeOfTheAccountOnly_HoweverItIsTyped()
    {
        var party = await NewPartyAsync();
        var request = await Consents.RequestAsync(party);

        (await Consents.FindRequestAsync(party.AccountId, request.Code.Replace("-", string.Empty))).Should().Be(request);
        (await Consents.FindRequestAsync(party.AccountId, $" {request.Code.Replace('-', ' ')} ")).Should().Be(request);

        (await Consents.FindRequestAsync(NewAccountId(), request.Code)).Should().BeNull("a code works only for the account the app acts for");
        (await Consents.FindRequestAsync(party.AccountId, OtherCode(request.Code))).Should().BeNull();
        (await Consents.FindRequestAsync(party.AccountId, "no code")).Should().BeNull();

        _clock.Now = request.ExpiresAt;
        (await Consents.FindRequestAsync(party.AccountId, request.Code)).Should().BeNull();
    }

    [Fact]
    public async Task Approve_GivesTheConsentUntilItsEnd_RecordsIt_AndUsesTheCodeUp()
    {
        var party = await NewPartyAsync();
        var request = await Consents.RequestAsync(party);
        WriteConsent? consent = null;
        WriteConsent? again = null;

        var added = await AddedAsync(party, async () =>
        {
            consent = await ApproveAsync(party, request.Code, hours: 8);
            again = await ApproveAsync(party, request.Code, hours: 168);
        });

        consent!.Party.Should().Be(party);
        consent.GivenAt.Should().Be(_clock.Now);
        consent.ExpiresAt.Should().Be(_clock.Now.AddHours(8));
        again.Should().BeNull("a code works once");
        (await Consents.FindRequestAsync(party.AccountId, request.Code)).Should().BeNull();
        (await Consents.FindConsentAsync(party)).Should().Be(consent);
        added.Should().ContainSingle().Which.ShouldMatch(new ExpectedAccessAudit(AccessAuditAction.WriteConsentGiven, party.AccessPointKey, Person(party))
        {
            Target = AccessAuditTarget.ClientApp(ClientId),
            NewValue = """{"Actor":"mcp","ExpiresAt":"2026-12-28T20:00:00+00:00"}""",
        });
    }

    [Fact]
    public async Task Approve_OfANewRequest_ReplacesTheConsent_AndRecordsTheFormerOne()
    {
        var party = await NewPartyAsync();
        var first = await GiveAsync(party, hours: 1);
        _clock.Now = _clock.Now.AddMinutes(30);
        WriteConsent? second = null;

        var added = await AddedAsync(party, async () => second = await GiveAsync(party, hours: 24));

        second!.Id.Should().Be(first.Id);
        (await Consents.GetConsentsAsync(party.AccountId)).Should().Equal(second);
        added.Should().ContainSingle().Which.ShouldMatch(new ExpectedAccessAudit(AccessAuditAction.WriteConsentGiven, party.AccessPointKey, Person(party))
        {
            Target = AccessAuditTarget.ClientApp(ClientId),
            OldValue = """{"Actor":"mcp","ExpiresAt":"2026-12-28T13:00:00+00:00"}""",
            NewValue = """{"Actor":"mcp","ExpiresAt":"2026-12-29T12:30:00+00:00"}""",
        });

        // an ended consent allowed nothing any more, so the next one has no old value
        _clock.Now = second.ExpiresAt;
        added = await AddedAsync(party, () => GiveAsync(party));
        added.Should().ContainSingle().Which.OldValue.Should().BeNull();
    }

    [Fact]
    public async Task Approve_AnUnknownAForeignOrAnExpiredCode_GivesNothing_AndWritesNothing()
    {
        var party = await NewPartyAsync();
        var stranger = party with { AccountId = NewAccountId() };
        var request = await Consents.RequestAsync(party);
        var stored = await ReadRawAsync(WriteConsentRequestEntity.IdOf(party));

        var added = await AddedAsync(party, async () =>
        {
            (await ApproveAsync(party, OtherCode(request.Code))).Should().BeNull();
            (await ApproveAsync(stranger, request.Code)).Should().BeNull();
            _clock.Now = request.ExpiresAt;
            (await ApproveAsync(party, request.Code)).Should().BeNull();
        });

        added.Should().BeEmpty();
        JToken.DeepEquals(await ReadRawAsync(WriteConsentRequestEntity.IdOf(party)), stored).Should().BeTrue("the request was not touched");
        (await ReadRawAsync(WriteConsentEntity.IdOf(party))).Should().BeNull();
        (await ReadRawAsync(WriteConsentEntity.IdOf(stranger))).Should().BeNull();
    }

    // Two requests of one account can draw the same code. The person saw one of the two apps, so approving "one of them"
    // would be a guess: the code finds none until one of them ends.
    [Fact]
    public async Task ACodeThatTwoRequestsHave_FindsNone_AndAllowsNone()
    {
        var party = await NewPartyAsync();
        var otherApp = party with { ClientId = "client_other" };
        var request = await Consents.RequestAsync(party);
        var twin = WriteConsentRequestEntity.Create(otherApp, request.Code, _clock.Now.AddMinutes(5), _clock.Now);
        await Core.UpsertItemAsync(twin, new PartitionKey(AccessPointEntity.Partition));

        (await Consents.FindRequestAsync(party.AccountId, request.Code)).Should().BeNull();
        (await AddedAsync(party, async () => (await ApproveAsync(party, request.Code)).Should().BeNull())).Should().BeEmpty();
        (await Consents.FindConsentAsync(party)).Should().BeNull();
        (await Consents.FindConsentAsync(otherApp)).Should().BeNull();

        _clock.Now = twin.ExpiresAt;

        (await ApproveAsync(party, request.Code))!.Party.Should().Be(party, "only one of the two waits now");
        (await Consents.FindConsentAsync(otherApp)).Should().BeNull();
    }

    // The app asks again while the person presses Allow: the request changes under the approval, which reads it again.
    [Fact]
    public async Task Approve_WhileTheAppAsksAgain_StillGivesTheConsent()
    {
        var party = await NewPartyAsync();
        var request = await Consents.RequestAsync(party);
        var storage = new InterceptedRepositoryProvider(Repositories);
        var isAskedAgain = false;

        storage.CoreInterceptor.BeforeBatch = async _ =>
        {
            if (!isAskedAgain)
            {
                isAskedAgain = true;
                _clock.Now = _clock.Now.AddMinutes(1);
                await Consents.RequestAsync(party);
            }

            return null;
        };

        WriteConsent? consent = null;
        var added = await AddedAsync(party, async () => consent = await CreateService(storage).ApproveAsync(party.AccountId, request.Code, TimeSpan.FromHours(1), Person(party)));

        storage.CoreInterceptor.Batches.Select(batch => batch.StatusCode).Should().Equal(HttpStatusCode.PreconditionFailed, HttpStatusCode.OK);
        (await Consents.FindConsentAsync(party)).Should().NotBeNull().And.Be(consent);
        (await Consents.FindRequestAsync(party.AccountId, request.Code)).Should().BeNull();
        added.Should().ContainSingle();
    }

    [Fact]
    public async Task Approve_ForADeletedProject_IsRefused_AndGivesNothing()
    {
        var party = await NewPartyAsync();
        var request = await Consents.RequestAsync(party);
        await Context.Services.GetRequiredService<IDeletionService>().DeleteAccessPointAsync(party.AccessPointKey, AccessCaller.Account(OwnerId), TestContext.Current.CancellationToken);

        var added = await AddedAsync(party, async () =>
        {
            var approve = () => ApproveAsync(party, request.Code);
            (await approve.Should().ThrowAsync<TargetDeletedException>()).Which.ErrorCode.Should().Be(ErrorCodes.ProjectDeleted);
        });

        added.Should().BeEmpty();
        (await ReadRawAsync(WriteConsentEntity.IdOf(party))).Should().BeNull();
    }

    [Fact]
    public async Task FindConsent_FindsItForItsPartyOnly_UntilItsEnd()
    {
        var party = await NewPartyAsync();
        var sibling = await NewPartyAsync();
        var consent = await GiveAsync(party, hours: 1);

        (await Consents.FindConsentAsync(party)).Should().Be(consent);
        (await Consents.FindConsentAsync(party with { ClientId = "client_other" })).Should().BeNull();
        (await Consents.FindConsentAsync(party with { ActorId = "other" })).Should().BeNull();
        (await Consents.FindConsentAsync(party with { AccountId = NewAccountId() })).Should().BeNull();
        (await Consents.FindConsentAsync(party with { Project = sibling.Project })).Should().BeNull();

        // Cosmos DB removes the document some time later, so the end itself decides
        _clock.Now = consent.ExpiresAt;
        (await Consents.FindConsentAsync(party)).Should().BeNull();
        (await ReadRawAsync(WriteConsentEntity.IdOf(party))).Should().NotBeNull();
    }

    [Fact]
    public async Task FindConsent_InAProjectCreatedAgainUnderItsName_FindsNone()
    {
        var party = await NewPartyAsync();
        await GiveAsync(party);

        // the end of a purge without its stage of the consents: the name is free, the consent is still there
        await Core.DeleteItemAsync<AccessPointEntity>($"{AccessPointEntity.IdPrefix}{party.AccessPointKey}", new PartitionKey(AccessPointEntity.Partition));
        (await Consents.FindConsentAsync(party)).Should().BeNull();
        await CreateProjectAsync(party.Project);

        (await Consents.FindConsentAsync(party)).Should().BeNull("it was given for the former project");

        // a consent for the new project takes its place, and the record doesn't name the former one as its old value
        WriteConsent? renewed = null;
        var added = await AddedAsync(party, async () => renewed = await GiveAsync(party));
        (await Consents.FindConsentAsync(party)).Should().NotBeNull().And.Be(renewed);
        added.Should().ContainSingle().Which.OldValue.Should().BeNull();
    }

    [Theory]
    [MemberData(nameof(ClientIds))]
    public async Task AClientId_OfAnyShape_CanBeGivenAConsentAndLoseIt(string clientId)
    {
        var party = await NewPartyAsync() with { ClientId = clientId };

        var consent = await GiveAsync(party);

        consent.Party.ClientId.Should().Be(clientId);
        (await Consents.FindConsentAsync(party)).Should().Be(consent);
        (await Consents.RevokeAsync(party.AccountId, consent.Id, Person(party))).Should().BeTrue();
        (await Consents.FindConsentAsync(party)).Should().BeNull();
    }

    [Fact]
    public async Task GetConsents_ListsTheLiveOnesOfTheAccount_TheNewestFirst()
    {
        var first = await NewPartyAsync();
        var oldest = await GiveAsync(first, hours: 24);
        _clock.Now = _clock.Now.AddMinutes(1);
        var shortest = await GiveAsync(await NewPartyAsync(first.AccountId), hours: 1);
        _clock.Now = _clock.Now.AddMinutes(1);
        var newest = await GiveAsync(first with { ClientId = "client_other" }, hours: 24);
        await GiveAsync(first with { AccountId = NewAccountId() });
        await Consents.RequestAsync(first);

        (await Consents.GetConsentsAsync(first.AccountId)).Should().Equal(newest, shortest, oldest);

        _clock.Now = shortest.ExpiresAt;
        (await Consents.GetConsentsAsync(first.AccountId)).Should().Equal(newest, oldest);
    }

    [Fact]
    public async Task Revoke_TakesTheConsentBackAtOnce_AndRecordsIt()
    {
        var party = await NewPartyAsync();
        var consent = await GiveAsync(party, hours: 1);

        var added = await AddedAsync(party, async () =>
        {
            (await Consents.RevokeAsync(party.AccountId, consent.Id, Person(party))).Should().BeTrue();
            (await Consents.FindConsentAsync(party)).Should().BeNull();
            (await Consents.RevokeAsync(party.AccountId, consent.Id, Person(party))).Should().BeFalse();
        });

        (await Consents.GetConsentsAsync(party.AccountId)).Should().BeEmpty();
        added.Should().ContainSingle().Which.ShouldMatch(new ExpectedAccessAudit(AccessAuditAction.WriteConsentRevoked, party.AccessPointKey, Person(party))
        {
            Target = AccessAuditTarget.ClientApp(ClientId),
            OldValue = """{"Actor":"mcp","ExpiresAt":"2026-12-28T13:00:00+00:00"}""",
        });
    }

    [Fact]
    public async Task Revoke_OfAForeignOrAnEndedConsent_OrOfAStrangeId_IsFalse_AndRecordsNothing()
    {
        var party = await NewPartyAsync();
        var consent = await GiveAsync(party, hours: 1);
        var waiting = party with { ClientId = "client_other" };
        await Consents.RequestAsync(waiting);

        var added = await AddedAsync(party, async () =>
        {
            (await Consents.RevokeAsync(NewAccountId(), consent.Id, Person(party))).Should().BeFalse("it is the consent of another account");

            // the id comes from a route and must never name another document of the partition
            foreach (var id in new[] { string.Empty, "x", $"{WriteConsentEntity.IdPrefix}{consent.Id}", $"../{consent.Id}", consent.Id.ToUpperInvariant(), new string('0', 64), WriteConsentEntity.HashOf(waiting) })
            {
                (await Consents.RevokeAsync(party.AccountId, id, Person(party))).Should().BeFalse($"'{id}' is no consent");
            }

            (await Consents.FindConsentAsync(party)).Should().Be(consent);

            _clock.Now = consent.ExpiresAt;
            (await Consents.RevokeAsync(party.AccountId, consent.Id, Person(party))).Should().BeFalse("it has ended");
        });

        added.Should().BeEmpty();
    }

    // Two serializers meet here: the SDK writes the documents, the service reads them. A member under a wrong name would
    // leave a document without its id or its ttl.
    [Fact]
    public async Task TheStoredDocuments_CarryTheirIdAndTheirTtl()
    {
        var party = await NewPartyAsync();
        await Consents.RequestAsync(party);
        var request = await ReadRawAsync(WriteConsentRequestEntity.IdOf(party));
        await GiveAsync(party, hours: 2);
        var consent = await ReadRawAsync(WriteConsentEntity.IdOf(party));
        var point = await ReadRawAsync($"{AccessPointEntity.IdPrefix}{party.AccessPointKey}");

        NamesOf(request!).Should().BeEquivalentTo("id", "PartitionKey", "AccountId", "ActorId", "ClientId", "AccessPointKey", "Code", "ExpiresAt", "ttl");
        request!.Value<int>("ttl").Should().Be(15 * 60);
        NamesOf(consent!).Should().BeEquivalentTo("id", "PartitionKey", "AccountId", "ActorId", "ClientId", "AccessPointKey", "ProjectInstance", "ProjectCreatedAt", "GivenAt", "ExpiresAt", "ttl");
        consent!.Value<int>("ttl").Should().Be(2 * 60 * 60);
        consent.Value<string>("ProjectInstance").Should().NotBeNullOrEmpty().And.Be(point!.Value<string>("Instance"));
    }

    private static string NewAccountId() => $"wcn-acc-{Guid.NewGuid():N}";

    // The person in a direct call, never the app: every record names them.
    private static AccessCaller Person(WriteConsentParty party) => AccessCaller.Account(party.AccountId, "Ada") with { CorrelationId = "corr-1" };

    // A code that no request of the test has.
    private static string OtherCode(string code) => $"{code[..^1]}{(code[^1] == '0' ? '1' : '0')}";

    // The members of a stored document without those of Cosmos DB (_etag, _ts, ...).
    private static IEnumerable<string> NamesOf(JObject document)
    {
        return document.Properties().Select(property => property.Name).Where(name => !name.StartsWith('_'));
    }

    private CosmosWriteConsentService CreateService(IContainerRepositoryProvider storage) => new(
        storage,
        Context.Services.GetRequiredService<IOptions<JsonSerializerOptions>>(),
        AccessAuditRecords.Default,
        _clock);

    private Task<WriteConsent?> ApproveAsync(WriteConsentParty party, string code, int hours = 24)
    {
        return Consents.ApproveAsync(party.AccountId, code, TimeSpan.FromHours(hours), Person(party));
    }

    private async Task<WriteConsent> GiveAsync(WriteConsentParty party, int hours = 24)
    {
        var request = await Consents.RequestAsync(party);
        return (await ApproveAsync(party, request.Code, hours))!;
    }

    private Task<IReadOnlyList<AccessAuditEntity>> AddedAsync(WriteConsentParty party, Func<Task> change)
    {
        return StoredAccessAudit.AddedByAsync(() => StoredAccessAudit.ReadCoreAsync(Repositories, party.AccessPointKey), change);
    }

    private async Task<JObject?> ReadRawAsync(string id)
    {
        try
        {
            return (await Core.ReadItemAsync<JObject>(id, new PartitionKey(AccessPointEntity.Partition))).Resource;
        }
        catch (CosmosException exception) when (exception.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    // An app that acts through the MCP server for an account, in a new project.
    private async Task<WriteConsentParty> NewPartyAsync(string? accountId = null)
    {
        var project = $"p-{Guid.NewGuid():N}"[..14];
        await CreateProjectAsync(project);
        return new WriteConsentParty(accountId ?? NewAccountId(), "mcp", ClientId, Organization, project);
    }

    private async Task CreateProjectAsync(string project)
    {
        if (await Access.GetAccountAsync(OwnerId) is null)
        {
            await Access.CreateAccountAsync(
                new AccountCreate
                {
                    IdentityId = OwnerId,
                    UserName = "owner@example.com",
                    Name = "Owner",
                    Organization = Organization,
                    Project = "base",
                },
                AccessCaller.System);
        }

        await Access.CreateAccessPointAsync(
            new AccessPointCreate
            {
                Organization = Organization,
                Project = project,
                OwnerId = OwnerId,
            },
            AccessCaller.System);
    }

    private sealed class TestClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; }

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
