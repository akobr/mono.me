#nullable enable

using System;
using System.Linq;
using System.Net;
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

namespace _42.Platform.Storyteller.Backend.CosmosDb.UnitTests;

// The type of an organization (spec 424-458, section 4): decided when it is created, one personal organization per
// account, the switch to commercial by an Owner, and both ways by the operator.
public class OrganizationTypeTests(Startup startup)
    : BaseTestsClass(startup)
{
    private static readonly DateTimeOffset Start = new(2026, 12, 27, 9, 0, 0, TimeSpan.Zero);

    private readonly TestClock _clock = new() { Now = Start };

    private IContainerRepositoryProvider Repositories => Context.Services.GetRequiredService<IContainerRepositoryProvider>();

    private IOptions<JsonSerializerOptions> SerializerOptions => Context.Services.GetRequiredService<IOptions<JsonSerializerOptions>>();

    private CosmosAccessService Access => new(Repositories, SerializerOptions, audit: Audit, timeProvider: _clock);

    // A point is created at the time of its record.
    private AccessAuditRecords Audit => new(Options.Create(new AccessAuditOptions()), _clock);

    private CosmosOrganizationOperator Operator => new(Repositories, SerializerOptions, timeProvider: _clock);

    [Theory]
    [InlineData(AgreementSignUps.Consumer, OrganizationTypes.Personal)]
    [InlineData(AgreementSignUps.Business, OrganizationTypes.Commercial)]
    [InlineData(null, OrganizationTypes.Commercial)]
    public async Task CreateAccount_WithoutAType_TakesTheOneOfTheCapacity(string? signedUpAs, string expected)
    {
        var id = NewAccountId();
        var organization = NewOrganizationName();

        await CreateAccountAsync(id, signedUpAs, organization);

        var point = await Access.GetAccessPointAsync(organization);
        point!.Type.Should().Be(expected);
        (await Access.GetAccessPointAsync($"{organization}.base"))!.Type.Should().BeNull("only an organization has a type");
        var stored = await ReadPointAsync(organization);
        stored.CreatedAt.Should().Be(Start);
        stored.TypeChangedAt.Should().BeNull();
        stored.PersonalAccountId.Should().Be(expected == OrganizationTypes.Personal ? id : null);
        (await ReadPointAsync($"{organization}.base")).CreatedAt.Should().Be(Start);
        (await ReadAccountAsync(id)).PersonalOrganization.Should().Be(expected == OrganizationTypes.Personal ? organization : null);
        (await StoredAccessAudit.ReadCoreAsync(Repositories, organization)).Should().ContainSingle().Which.Detail.Should().Be($"Type: {expected}");
    }

    [Fact]
    public async Task Create_CommercialForAPrivatePerson_NeedsABusinessAccount()
    {
        var id = NewAccountId();
        var organization = NewOrganizationName();
        await CreateAccountAsync(id, AgreementSignUps.Consumer);

        var create = () => CreateAsync(id, organization, OrganizationTypes.Commercial);

        (await create.Should().ThrowAsync<ConflictException>()).Which.ErrorCode.Should().Be(ErrorCodes.BusinessAccountRequired);
        (await Access.GetAccessPointAsync(organization)).Should().BeNull();
    }

    // One per account, for a business account too; commercial ones don't count.
    [Fact]
    public async Task Create_ASecondPersonalOrganization_IsRefusedByName()
    {
        var id = NewAccountId();
        var first = NewOrganizationName();
        var second = NewOrganizationName();
        await CreateAccountAsync(id, AgreementSignUps.Business, NewOrganizationName());
        await CreateAsync(id, first, OrganizationTypes.Personal);

        var create = () => CreateAsync(id, second, OrganizationTypes.Personal);

        var refusal = (await create.Should().ThrowAsync<ConflictException>()).Which;
        refusal.ErrorCode.Should().Be(ErrorCodes.PersonalOrganizationExists);
        refusal.Message.Should().Contain($"'{first}'");
        (await Access.GetAccessPointAsync(second)).Should().BeNull();
        (await ReadAccountAsync(id)).PersonalOrganization.Should().Be(first);
        await CreateAsync(id, second, OrganizationTypes.Commercial);
        (await Access.GetAccessPointAsync(second))!.Type.Should().Be(OrganizationTypes.Commercial);
    }

    // Two requests at once: the second one's batch fails on the ETag of the account, and its retry reads the first name.
    [Fact]
    public async Task Create_TwoPersonalOrganizationsAtOnce_StoresOne()
    {
        var id = NewAccountId();
        var first = NewOrganizationName();
        var second = NewOrganizationName();
        await CreateAccountAsync(id, AgreementSignUps.Consumer);
        var (access, storage) = InterceptedAccess();
        var batches = 0;
        storage.CoreInterceptor.BeforeBatch = async _ =>
        {
            if (++batches == 1)
            {
                await CreateAsync(id, first);
            }

            return null;
        };

        var create = () => access.CreateAccessPointAsync(NewPoint(id, second), AccessCaller.Account(id));

        (await create.Should().ThrowAsync<ConflictException>()).Which.ErrorCode.Should().Be(ErrorCodes.PersonalOrganizationExists);
        storage.CoreInterceptor.Batches.Select(batch => batch.StatusCode).Should().Equal(HttpStatusCode.PreconditionFailed);
        (await Access.GetAccessPointAsync(first))!.Type.Should().Be(OrganizationTypes.Personal);
        (await Access.GetAccessPointAsync(second)).Should().BeNull();
    }

    // A purge deletes the access point and never touches the account: the name it keeps stops counting.
    [Fact]
    public async Task Create_AfterThePersonalOrganizationIsGone_AllowsANewOne()
    {
        var id = NewAccountId();
        var first = NewOrganizationName();
        var second = NewOrganizationName();
        await CreateAccountAsync(id, AgreementSignUps.Consumer, first);
        await Repositories.GetCore().Container.DeleteItemAsync<AccessPointEntity>(
            $"{AccessPointEntity.IdPrefix}{first}",
            new PartitionKey(AccessPointEntity.Partition),
            cancellationToken: TestContext.Current.CancellationToken);

        await CreateAsync(id, second);

        (await Access.GetAccessPointAsync(second))!.Type.Should().Be(OrganizationTypes.Personal);
        (await ReadAccountAsync(id)).PersonalOrganization.Should().Be(second);
    }

    // A deleted personal organization can be restored, so it counts until its purge; the message says what frees the account.
    [Fact]
    public async Task Create_WhileThePersonalOrganizationIsDeleted_IsRefusedUntilItsPurge()
    {
        var id = NewAccountId();
        var first = NewOrganizationName();
        var second = NewOrganizationName();
        await CreateAccountAsync(id, AgreementSignUps.Business, first, OrganizationTypes.Personal);
        var commercial = NewOrganizationName();
        await CreateAsync(id, commercial);
        await DeleteAsync(first);

        var create = () => CreateAsync(id, second, OrganizationTypes.Personal);

        var refusal = (await create.Should().ThrowAsync<ConflictException>()).Which;
        refusal.ErrorCode.Should().Be(ErrorCodes.PersonalOrganizationExists);
        refusal.Message.Should().Contain($"'{first}'").And.Contain("counts until it is purged: after 2027-01-10 09:00:00Z");
        await OperatorRefusedAsync<ConflictException>(commercial, OrganizationTypes.Personal, null, ErrorCodes.PersonalOrganizationExists);

        // The stub a purge leaves keeps the name only: neither the type nor the account.
        await PurgeAsync(first);
        await CreateAsync(id, second, OrganizationTypes.Personal);
        (await ReadAccountAsync(id)).PersonalOrganization.Should().Be(second);
    }

    // Nobody changes a deleted organization, the operator neither; the stub of a purged one is no organization.
    [Fact]
    public async Task SetType_OfADeletedOrganization_IsRefused()
    {
        var id = NewAccountId();
        var organization = NewOrganizationName();
        await CreateAccountAsync(id, AgreementSignUps.Business, organization, OrganizationTypes.Personal);
        await DeleteAsync(organization);

        await RefusedAsync<TargetDeletedException>(organization, OrganizationTypes.Commercial, id, ErrorCodes.OrganizationDeleted);
        await OperatorRefusedAsync<TargetDeletedException>(organization, OrganizationTypes.Commercial, null, ErrorCodes.OrganizationDeleted);
        await OperatorRefusedAsync<TargetDeletedException>(organization, OrganizationTypes.Personal, null, ErrorCodes.OrganizationDeleted);
        (await ReadPointAsync(organization)).Type.Should().Be(OrganizationTypes.Personal);

        await PurgeAsync(organization);
        await OperatorRefusedAsync<NotFoundException>(organization, OrganizationTypes.Commercial, null, ErrorCodes.NotFound);
    }

    // The name of the purged organization is free, and another account took it.
    [Fact]
    public async Task Create_WhenTheNameBelongsToAnotherAccountNow_AllowsANewOne()
    {
        var id = NewAccountId();
        var other = NewAccountId();
        var first = NewOrganizationName();
        await CreateAccountAsync(id, AgreementSignUps.Consumer, first);

        foreach (var key in new[] { $"{first}.base", first })
        {
            await Repositories.GetCore().Container.DeleteItemAsync<AccessPointEntity>(
                $"{AccessPointEntity.IdPrefix}{key}",
                new PartitionKey(AccessPointEntity.Partition),
                cancellationToken: TestContext.Current.CancellationToken);
        }

        await CreateAccountAsync(other, AgreementSignUps.Consumer);
        await Access.CreateAccessPointAsync(NewPoint(other, first), AccessCaller.Account(other));

        var second = NewOrganizationName();
        await CreateAsync(id, second);

        (await ReadAccountAsync(id)).PersonalOrganization.Should().Be(second);
        (await ReadPointAsync(first)).PersonalAccountId.Should().Be(other);
    }

    [Fact]
    public async Task Create_PersonalForAnOwnerWithoutAnAccount_IsInvalid()
    {
        var create = () => CreateAsync(NewAccountId(), NewOrganizationName(), OrganizationTypes.Personal);

        (await create.Should().ThrowAsync<InvalidInputException>()).Which.ErrorCode.Should().Be(ErrorCodes.InvalidOrganizationType);
    }

    [Fact]
    public async Task Create_AProjectInAnExistingOrganization_KeepsItsType()
    {
        var id = NewAccountId();
        var organization = NewOrganizationName();
        await CreateAccountAsync(id, AgreementSignUps.Consumer, organization);
        var before = await ReadPointAsync(organization);

        await Access.CreateAccessPointAsync(NewPoint(id, organization, project: "second"), AccessCaller.Account(id));
        await Access.CreateAccessPointAsync(NewPoint(id, organization, OrganizationTypes.Personal, "third"), AccessCaller.Account(id));
        var other = () => Access.CreateAccessPointAsync(NewPoint(id, organization, OrganizationTypes.Commercial, "fourth"), AccessCaller.Account(id));

        (await other.Should().ThrowAsync<InvalidInputException>()).Which.ErrorCode.Should().Be(ErrorCodes.InvalidOrganizationType);
        (await ReadPointAsync(organization)).Should().BeEquivalentTo(before);
        (await Access.GetAccessPointAsync($"{organization}.fourth")).Should().BeNull();
    }

    [Fact]
    public async Task SetType_ToCommercial_ByABusinessOwner_ChangesTheOrganizationOnly()
    {
        var id = NewAccountId();
        var organization = NewOrganizationName();
        await CreateAccountAsync(id, AgreementSignUps.Consumer, organization);
        await AcceptAsBusinessAsync(id);
        _clock.Now = Start.AddDays(3);

        var point = await Access.SetOrganizationTypeAsync(organization, OrganizationTypes.Commercial, AccessCaller.Account(id, "Ada"));

        point.Type.Should().Be(OrganizationTypes.Commercial);
        var stored = await ReadPointAsync(organization);
        stored.Type.Should().Be(OrganizationTypes.Commercial);
        stored.TypeChangedAt.Should().Be(Start.AddDays(3));
        stored.PersonalAccountId.Should().BeNull();
        stored.CreatedAt.Should().Be(Start);
        stored.AccessMap.Should().Contain(id, AccountRole.Owner);
        var record = (await StoredAccessAudit.ReadCoreAsync(Repositories, organization)).Last();
        (record.Action, record.OldValue, record.NewValue).Should().Be((AccessAuditAction.OrganizationTypeChanged, "Personal", "Commercial"));

        // Again changes and records nothing, and the account may have a personal organization once more.
        await Access.SetOrganizationTypeAsync(organization, OrganizationTypes.Commercial, AccessCaller.Account(id));
        (await StoredAccessAudit.ReadCoreAsync(Repositories, organization)).Should().HaveCount(2);
        (await ReadPointAsync(organization)).TypeChangedAt.Should().Be(Start.AddDays(3));
        await CreateAsync(id, NewOrganizationName(), OrganizationTypes.Personal);
    }

    [Fact]
    public async Task SetType_Refusals_ChangeNothing()
    {
        var id = NewAccountId();
        var member = NewAccountId();
        var personal = NewOrganizationName();
        var commercial = NewOrganizationName();
        await CreateAccountAsync(id, AgreementSignUps.Consumer, personal);
        await CreateAccountAsync(member, AgreementSignUps.Business, commercial);
        await Access.JoinAccessPointAsync(personal, member, AccountRole.Administrator, AccessCaller.System);
        var before = await ReadPointAsync(personal);

        await RefusedAsync<ConflictException>(personal, OrganizationTypes.Commercial, id, ErrorCodes.BusinessAccountRequired);
        await RefusedAsync<AccessDeniedException>(personal, OrganizationTypes.Commercial, member, ErrorCodes.AccessDenied);
        await RefusedAsync<ConflictException>(commercial, OrganizationTypes.Personal, member, ErrorCodes.OrganizationTypeChangeRefused);
        await RefusedAsync<InvalidInputException>(personal, "Private", id, ErrorCodes.InvalidOrganizationType);
        await RefusedAsync<NotFoundException>(NewOrganizationName(), OrganizationTypes.Commercial, id, ErrorCodes.NotFound);
        await RefusedAsync<NotFoundException>($"{personal}.base", OrganizationTypes.Commercial, id, ErrorCodes.NotFound);

        (await ReadPointAsync(personal)).Should().BeEquivalentTo(before);
        (await Access.GetAccessPointAsync(commercial))!.Type.Should().Be(OrganizationTypes.Commercial);
    }

    // The Owner lost the role between the check of the API and the replace: the retry decides on fresh data.
    [Fact]
    public async Task SetType_OwnerDemotedMeanwhile_IsAccessDenied()
    {
        var id = NewAccountId();
        var other = NewAccountId();
        var organization = NewOrganizationName();
        await CreateAccountAsync(id, AgreementSignUps.Consumer, organization);
        await CreateAccountAsync(other, AgreementSignUps.Business);
        await AcceptAsBusinessAsync(id);
        await Access.JoinAccessPointAsync(organization, other, AccountRole.Owner, AccessCaller.System);
        var (access, storage) = InterceptedAccess();
        var batches = 0;
        storage.CoreInterceptor.BeforeBatch = async _ =>
        {
            if (++batches == 1)
            {
                await Access.SetMemberRoleAsync(organization, id, AccountRole.Reader, AccessCaller.Account(other));
            }

            return null;
        };

        var set = () => access.SetOrganizationTypeAsync(organization, OrganizationTypes.Commercial, AccessCaller.Account(id));

        await set.Should().ThrowAsync<AccessDeniedException>();
        (await Access.GetAccessPointAsync(organization))!.Type.Should().Be(OrganizationTypes.Personal);
    }

    [Fact]
    public async Task Operator_SwitchesBothWays()
    {
        var id = NewAccountId();
        var organization = NewOrganizationName();
        await CreateAccountAsync(id, AgreementSignUps.Business, organization);
        _clock.Now = Start.AddDays(1);

        var change = await Operator.SetTypeAsync(organization, OrganizationTypes.Personal);

        change.Should().Be(new OrganizationTypeChange(organization, OrganizationTypes.Commercial, OrganizationTypes.Personal, id));
        var stored = await ReadPointAsync(organization);
        (stored.Type, stored.PersonalAccountId, stored.TypeChangedAt).Should().Be((OrganizationTypes.Personal, id, Start.AddDays(1)));
        var account = await ReadAccountAsync(id);
        account.PersonalOrganization.Should().Be(organization);
        account.Agreements.Should().HaveCount(1);
        var record = (await StoredAccessAudit.ReadCoreAsync(Repositories, organization)).Last();
        (record.Action, record.OldValue, record.NewValue, record.Actor.Kind).Should().Be((AccessAuditAction.OrganizationTypeChanged, "Commercial", "Personal", AuditActorKind.System));

        (await Operator.SetTypeAsync(organization, OrganizationTypes.Personal, id)).IsChanged.Should().BeFalse();
        var again = () => CreateAsync(id, NewOrganizationName(), OrganizationTypes.Personal);
        (await again.Should().ThrowAsync<ConflictException>()).Which.ErrorCode.Should().Be(ErrorCodes.PersonalOrganizationExists);

        (await Operator.SetTypeAsync(organization, OrganizationTypes.Commercial)).IsChanged.Should().BeTrue();
        (await ReadPointAsync(organization)).PersonalAccountId.Should().BeNull();
        await CreateAsync(id, NewOrganizationName(), OrganizationTypes.Personal);
    }

    // An older API drops the name from the account when it writes it, and leaves the organization as it is.
    [Fact]
    public async Task Operator_NamesAPersonalOrganizationOnItsAccountAgain()
    {
        var id = NewAccountId();
        var organization = NewOrganizationName();
        await CreateAccountAsync(id, AgreementSignUps.Consumer, organization);
        var account = await ReadAccountAsync(id);
        await Repositories.GetCore().Container.ReplaceItemAsync(
            account with { PersonalOrganization = null },
            id,
            new PartitionKey(AccessPointEntity.Partition),
            cancellationToken: TestContext.Current.CancellationToken);

        var repaired = await Operator.SetTypeAsync(organization, OrganizationTypes.Personal);

        (repaired.IsChanged, repaired.IsAccountRepaired, repaired.AccountId).Should().Be((false, true, id));
        (await ReadAccountAsync(id)).PersonalOrganization.Should().Be(organization);
        var second = () => CreateAsync(id, NewOrganizationName(), OrganizationTypes.Personal);
        (await second.Should().ThrowAsync<ConflictException>()).Which.ErrorCode.Should().Be(ErrorCodes.PersonalOrganizationExists);
        (await Operator.SetTypeAsync(organization, OrganizationTypes.Personal)).IsAccountRepaired.Should().BeFalse();
    }

    // The Owner used the gap: the operator decides which one stays personal.
    [Fact]
    public async Task Operator_WithASecondPersonalOrganization_IsRefusedByName()
    {
        var id = NewAccountId();
        var first = NewOrganizationName();
        await CreateAccountAsync(id, AgreementSignUps.Consumer, first);
        var account = await ReadAccountAsync(id);
        await Repositories.GetCore().Container.ReplaceItemAsync(
            account with { PersonalOrganization = null },
            id,
            new PartitionKey(AccessPointEntity.Partition),
            cancellationToken: TestContext.Current.CancellationToken);
        var second = NewOrganizationName();
        await CreateAsync(id, second, OrganizationTypes.Personal);

        await OperatorRefusedAsync<ConflictException>(first, OrganizationTypes.Personal, null, ErrorCodes.PersonalOrganizationExists);
        (await ReadAccountAsync(id)).PersonalOrganization.Should().Be(second);
    }

    [Fact]
    public async Task Operator_Refusals_ChangeNothing()
    {
        var id = NewAccountId();
        var other = NewAccountId();
        var personal = NewOrganizationName();
        var commercial = NewOrganizationName();
        await CreateAccountAsync(id, AgreementSignUps.Business, commercial);
        await CreateAsync(id, personal, OrganizationTypes.Personal);
        await CreateAccountAsync(other, AgreementSignUps.Business);

        await OperatorRefusedAsync<ConflictException>(commercial, OrganizationTypes.Personal, null, ErrorCodes.PersonalOrganizationExists);
        await OperatorRefusedAsync<InvalidInputException>(commercial, OrganizationTypes.Personal, other, ErrorCodes.InvalidOrganizationType);
        await OperatorRefusedAsync<InvalidInputException>(commercial, OrganizationTypes.Commercial, id, ErrorCodes.InvalidOrganizationType);
        await OperatorRefusedAsync<InvalidInputException>(personal, OrganizationTypes.Personal, other, ErrorCodes.InvalidOrganizationType);
        await OperatorRefusedAsync<NotFoundException>(NewOrganizationName(), OrganizationTypes.Personal, null, ErrorCodes.NotFound);

        // Two Owners: the operator names one.
        await Access.JoinAccessPointAsync(commercial, other, AccountRole.Owner, AccessCaller.System);
        await OperatorRefusedAsync<InvalidInputException>(commercial, OrganizationTypes.Personal, null, ErrorCodes.InvalidOrganizationType);
        (await ReadPointAsync(commercial)).Type.Should().Be(OrganizationTypes.Commercial);
        (await Operator.SetTypeAsync(commercial, OrganizationTypes.Personal, other)).AccountId.Should().Be(other);
    }

    private static string NewAccountId() => $"acc-{Guid.NewGuid():N}";

    private static string NewOrganizationName() => $"o-{Guid.NewGuid():N}"[..14];

    private static AccessPointCreate NewPoint(string ownerId, string organization, string? type = null, string project = "base") => new()
    {
        Organization = organization,
        Project = project,
        OrganizationType = type,
        OwnerId = ownerId,
    };

    private Task<AccessPoint> CreateAsync(string ownerId, string organization, string? type = null)
    {
        return Access.CreateAccessPointAsync(NewPoint(ownerId, organization, type), AccessCaller.Account(ownerId));
    }

    private Task<Account> CreateAccountAsync(string id, string? signedUpAs, string? organization = null, string? type = null)
    {
        return Access.CreateAccountAsync(
            new AccountCreate
            {
                IdentityId = id,
                UserName = $"{id}@example.com",
                Name = id,
                Organization = organization,
                Project = organization is null ? null : "base",
                OrganizationType = type,
                Agreement = signedUpAs is null ? null : new AgreementAcceptanceCreate
                {
                    CustomerLicenseVersion = "0.1",
                    DataProcessingVersion = signedUpAs == AgreementSignUps.Consumer ? null : "0.1",
                    Path = AgreementAcceptancePaths.Organization,
                    SignedUpAs = signedUpAs,
                },
            },
            AccessCaller.Account(id));
    }

    private Task<Account> AcceptAsBusinessAsync(string id)
    {
        return Access.AcceptAgreementsAsync(
            id,
            new AgreementAcceptanceCreate
            {
                CustomerLicenseVersion = "0.1",
                DataProcessingVersion = "0.1",
                Path = AgreementAcceptancePaths.SwitchToBusiness,
                SignedUpAs = AgreementSignUps.Business,
            },
            AccessCaller.Account(id));
    }

    private async Task RefusedAsync<TException>(string organization, string type, string callerId, string errorCode)
        where TException : StorytellerException
    {
        var set = () => Access.SetOrganizationTypeAsync(organization, type, AccessCaller.Account(callerId));
        (await set.Should().ThrowAsync<TException>()).Which.ErrorCode.Should().Be(errorCode);
    }

    private async Task OperatorRefusedAsync<TException>(string organization, string type, string? accountId, string errorCode)
        where TException : StorytellerException
    {
        var set = () => Operator.SetTypeAsync(organization, type, accountId);
        (await set.Should().ThrowAsync<TException>()).Which.ErrorCode.Should().Be(errorCode);
    }

    private (CosmosAccessService Access, InterceptedRepositoryProvider Storage) InterceptedAccess()
    {
        var storage = new InterceptedRepositoryProvider(Repositories);
        return (new CosmosAccessService(storage, SerializerOptions, audit: Audit, timeProvider: _clock), storage);
    }

    // The stamp a delete writes.
    private async Task DeleteAsync(string organization)
    {
        await ReplacePointAsync(await ReadPointAsync(organization) with
        {
            Deletion = new AccessPointDeletionEntity
            {
                DeletionId = Guid.CreateVersion7(Start).ToString("N"),
                DeletedAt = Start,
                DeletedBy = AuditActor.System,
                PurgeAfter = Start.AddDays(14),
            },
        });
    }

    // The stub a purge leaves (DeletionWorker), without its ttl.
    private async Task PurgeAsync(string organization)
    {
        var point = await ReadPointAsync(organization);
        await ReplacePointAsync(new AccessPointEntity
        {
            Key = point.Key,
            AccessMap = new(),
            Deletion = point.Deletion! with { PurgedAt = Start.AddDays(14) },
            CreatedAt = point.CreatedAt,
        });
    }

    private Task ReplacePointAsync(AccessPointEntity point)
    {
        return Repositories.GetCore().Container.ReplaceItemAsync(
            point,
            point.Id,
            new PartitionKey(AccessPointEntity.Partition),
            cancellationToken: TestContext.Current.CancellationToken);
    }

    private async Task<AccessPointEntity> ReadPointAsync(string key)
    {
        return (await Repositories.GetCore().Container.ReadItemAsync<AccessPointEntity>(
            $"{AccessPointEntity.IdPrefix}{key}",
            new PartitionKey(AccessPointEntity.Partition),
            cancellationToken: TestContext.Current.CancellationToken)).Resource;
    }

    private async Task<AccountEntity> ReadAccountAsync(string id)
    {
        return (await Repositories.GetCore().Container.ReadItemAsync<AccountEntity>(
            id,
            new PartitionKey(AccessPointEntity.Partition),
            cancellationToken: TestContext.Current.CancellationToken)).Resource;
    }

    private sealed class TestClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; }

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
