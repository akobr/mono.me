using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Accessing.Model;
using _42.Platform.Storyteller.Annotating;
using _42.Platform.Storyteller.DbCreator.DataSets;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace _42.Platform.Storyteller.DbCreator.UnitTests.DataSets;

// The provisioning of a target over Moq of the access model and the views: what the services refuse, and what someone
// else created in the meantime.
public class DataSetProvisionerTests
{
    private const string OwnerId = "user_01owner";

    private static readonly DataSetOwner Owner = new(OwnerId, OwnerId, OwnerId);
    private static readonly DataSetTarget Target = new("fabrikam", "invoicing-suite", "preview");

    private readonly Mock<IAccessService> _access = new();
    private readonly Mock<IViewService> _views = new();

    public DataSetProvisionerTests()
    {
        _views.Setup(views => views.GetViewsAsync(Target.Organization, Target.Project, false, true))
            .ReturnsAsync([new View { Name = "default", IsDefault = true }]);
    }

    // DbCreator is no one's actor: the owner owns what it creates, and the access audit records the System as who did it
    [Fact]
    public async Task Provision_ANewTarget_CreatesTheOwnersAccountAndTheProjectAsTheSystem()
    {
        (await Provision()).ShouldBe(new DataSetProvisioning(true, true, true, true));

        _access.Verify(
            access => access.CreateAccountAsync(It.Is<AccountCreate>(account => account.IdentityId == OwnerId), AccessCaller.System),
            Times.Once);
        _access.Verify(
            access => access.CreateAccessPointAsync(
                It.Is<AccessPointCreate>(point => point.OwnerId == OwnerId && point.Organization == Target.Organization && point.Project == Target.Project),
                AccessCaller.System),
            Times.Once);
        _access.Verify(access => access.CreateAccountAsync(It.IsAny<AccountCreate>(), It.IsAny<AccessCaller>()), Times.Once);
        _access.Verify(access => access.CreateAccessPointAsync(It.IsAny<AccessPointCreate>(), It.IsAny<AccessCaller>()), Times.Once);
    }

    [Fact]
    public async Task Provision_ADottedOrganizationThatIsAProject_IsRefusedBeforeAnythingIsWritten()
    {
        // the key of a project reads as an access point the owner owns, but a dotted name is never an organization
        _access.Setup(access => access.GetAccessPointAsync("42dotnet.main")).ReturnsAsync(new AccessPoint
        {
            Key = "42dotnet.main",
            AccessMap = new Dictionary<string, AccountRole> { [OwnerId] = AccountRole.Owner },
        });

        var exception = await Should.ThrowAsync<DataSetException>(
            () => Provisioner().ProvisionAsync(new DataSetTarget("42dotnet.main", "xyz", "default"), Owner, null, null, dryRun: false, TestContext.Current.CancellationToken));

        exception.Message.ShouldContain("organization name '42dotnet.main' is not valid");
        _access.Verify(access => access.CreateAccountAsync(It.IsAny<AccountCreate>(), It.IsAny<AccessCaller>()), Times.Never);
        _access.Verify(access => access.CreateAccessPointAsync(It.IsAny<AccessPointCreate>(), It.IsAny<AccessCaller>()), Times.Never);
    }

    [Fact]
    public async Task Provision_WhatTheAccessModelRefusesAfterAll_IsWrongInput()
    {
        _access.Setup(access => access.CreateAccessPointAsync(It.IsAny<AccessPointCreate>(), It.IsAny<AccessCaller>()))
            .ThrowsAsync(new AccessDeniedException("The account 'user_01owner' doesn't have owner rights to the organization 'fabrikam'."));

        (await Should.ThrowAsync<DataSetException>(() => Provision())).Message.ShouldContain("doesn't have owner rights");

        _access.Setup(access => access.CreateAccessPointAsync(It.IsAny<AccessPointCreate>(), It.IsAny<AccessCaller>()))
            .ThrowsAsync(new InvalidInputException("The project name 'x' is not valid.", ErrorCodes.InvalidName));

        (await Should.ThrowAsync<DataSetException>(() => Provision())).Message.ShouldBe("The project name 'x' is not valid.");

        _access.Setup(access => access.CreateAccessPointAsync(It.IsAny<AccessPointCreate>(), It.IsAny<AccessCaller>()))
            .ThrowsAsync(new ConflictException("The account 'user_01owner' has a personal organization already.", ErrorCodes.PersonalOrganizationExists));

        (await Should.ThrowAsync<DataSetException>(() => Provision())).Message.ShouldBe("The account 'user_01owner' has a personal organization already.");
    }

    [Fact]
    public async Task Provision_AViewNameTheRegistryRefuses_IsWrongInput()
    {
        _views.Setup(views => views.CreateViewAsync(Target.Organization, Target.Project, It.IsAny<ViewCreate>(), AuditActor.System))
            .ThrowsAsync(new InvalidInputException("The view name 'preview' is reserved.", ErrorCodes.InvalidName));

        (await Should.ThrowAsync<DataSetException>(() => Provision())).Message.ShouldBe("The view name 'preview' is reserved.");
    }

    [Fact]
    public async Task Provision_WhatWasCreatedInTheMeantime_IsUsedAsItIs()
    {
        _access.Setup(access => access.CreateAccountAsync(It.IsAny<AccountCreate>(), It.IsAny<AccessCaller>()))
            .ThrowsAsync(new ConflictException("The account exists.", ErrorCodes.AccountExists));
        _access.Setup(access => access.CreateAccessPointAsync(It.IsAny<AccessPointCreate>(), It.IsAny<AccessCaller>()))
            .ThrowsAsync(new ConflictException("The access point exists.", ErrorCodes.AccessPointExists));
        _views.Setup(views => views.CreateViewAsync(Target.Organization, Target.Project, It.IsAny<ViewCreate>(), AuditActor.System))
            .ThrowsAsync(new ConflictException("The view exists.", ErrorCodes.ViewExists));

        (await Provision()).ShouldBe(new DataSetProvisioning(false, false, false, false));

        _access.Verify(access => access.CreateAccountAsync(It.IsAny<AccountCreate>(), It.IsAny<AccessCaller>()), Times.Once);
        _access.Verify(access => access.CreateAccessPointAsync(It.IsAny<AccessPointCreate>(), It.IsAny<AccessCaller>()), Times.Once);
        _views.Verify(views => views.CreateViewAsync(Target.Organization, Target.Project, It.IsAny<ViewCreate>(), AuditActor.System), Times.Once);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(AccountRole.Contributor)]
    public async Task Provision_AnExistingProjectTheOwnerDoesNotAdminister_IsRefusedBeforeAnythingIsWritten(AccountRole? role)
    {
        var map = new Dictionary<string, AccountRole> { ["user_01other"] = AccountRole.Owner };
        if (role is { } given)
        {
            map[OwnerId] = given;
        }

        _access.Setup(access => access.GetAccessPointAsync(Target.ProjectKey)).ReturnsAsync(new AccessPoint { Key = Target.ProjectKey, AccessMap = map });

        (await Should.ThrowAsync<DataSetException>(() => Provision())).Message.ShouldContain("is not its Administrator or Owner");

        _access.Verify(access => access.CreateAccountAsync(It.IsAny<AccountCreate>(), It.IsAny<AccessCaller>()), Times.Never);
        _views.Verify(views => views.CreateViewAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<ViewCreate>(), It.IsAny<AuditActor>()), Times.Never);
    }

    [Theory]
    [InlineData(AccountRole.Administrator)]
    [InlineData(AccountRole.Owner)]
    public async Task Provision_AnExistingProjectTheOwnerAdministers_IsUsedAsItIs(AccountRole role)
    {
        _access.Setup(access => access.GetAccessPointAsync(Target.ProjectKey)).ReturnsAsync(new AccessPoint
        {
            Key = Target.ProjectKey,
            AccessMap = new Dictionary<string, AccountRole> { [OwnerId] = role },
        });

        (await Provision()).IsProjectCreated.ShouldBeFalse();

        _access.Verify(access => access.CreateAccessPointAsync(It.IsAny<AccessPointCreate>(), It.IsAny<AccessCaller>()), Times.Never);
    }

    [Fact]
    public async Task Provision_AProjectSomeoneElseCreatedInTheMeantime_IsRefusedWhenTheOwnerDoesNotAdministerIt()
    {
        _access.SetupSequence(access => access.GetAccessPointAsync(Target.ProjectKey))
            .ReturnsAsync((AccessPoint?)null)
            .ReturnsAsync(new AccessPoint
            {
                Key = Target.ProjectKey,
                AccessMap = new Dictionary<string, AccountRole> { ["user_01other"] = AccountRole.Owner },
            });
        _access.Setup(access => access.CreateAccessPointAsync(It.IsAny<AccessPointCreate>(), It.IsAny<AccessCaller>()))
            .ThrowsAsync(new ConflictException("The access point exists.", ErrorCodes.AccessPointExists));

        (await Should.ThrowAsync<DataSetException>(() => Provision())).Message.ShouldContain("is not its Administrator or Owner");

        _views.Verify(views => views.CreateViewAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<ViewCreate>(), It.IsAny<AuditActor>()), Times.Never);
    }

    // A deleted organization, project or view (424-390) is refused before anything is written, also in a dry run; the
    // ancestor's stamp names the refusal.
    [Theory]
    [InlineData(DeletionTargetKind.Organization, false)]
    [InlineData(DeletionTargetKind.Organization, true)]
    [InlineData(DeletionTargetKind.Project, false)]
    [InlineData(DeletionTargetKind.Project, true)]
    [InlineData(DeletionTargetKind.View, false)]
    [InlineData(DeletionTargetKind.View, true)]
    public async Task Provision_ADeletedTarget_IsRefusedBeforeAnythingIsWritten(DeletionTargetKind kind, bool dryRun)
    {
        var owned = new Dictionary<string, AccountRole> { [OwnerId] = AccountRole.Owner };
        _access.Setup(access => access.GetAccessPointAsync(Target.Organization)).ReturnsAsync(new AccessPoint
        {
            Key = Target.Organization,
            AccessMap = owned,
            Deletion = kind == DeletionTargetKind.Organization ? Notice(kind) : null,
        });
        _access.Setup(access => access.GetAccessPointAsync(Target.ProjectKey)).ReturnsAsync(new AccessPoint
        {
            Key = Target.ProjectKey,
            AccessMap = owned,
            Deletion = kind == DeletionTargetKind.Project ? Notice(kind) : null,
        });
        _views.Setup(views => views.GetViewsAsync(Target.Organization, Target.Project, false, true)).ReturnsAsync(
        [
            new View { Name = "default", IsDefault = true },
            new View { Name = Target.View, IsRegistered = true, Deletion = kind == DeletionTargetKind.View ? Notice(kind) : null },
        ]);

        var exception = await Should.ThrowAsync<DataSetException>(
            () => Provisioner().ProvisionAsync(Target, Owner, null, null, dryRun, TestContext.Current.CancellationToken));

        exception.Message.ShouldStartWith(kind switch
        {
            DeletionTargetKind.Organization => "Nothing is seeded: the organization 'fabrikam' was deleted on 2026-12-06 10:00:00Z (restorable until 2026-12-20 10:00:00Z).",
            DeletionTargetKind.Project => "Nothing is seeded: the project 'fabrikam.invoicing-suite' was deleted on ",
            _ => "Nothing is seeded: the view 'preview' of the project 'fabrikam.invoicing-suite' was deleted on ",
        });
        exception.Message.ShouldEndWith("Restore it first, or seed another target.");
        _access.Verify(access => access.CreateAccountAsync(It.IsAny<AccountCreate>(), It.IsAny<AccessCaller>()), Times.Never);
        _access.Verify(access => access.CreateAccessPointAsync(It.IsAny<AccessPointCreate>(), It.IsAny<AccessCaller>()), Times.Never);
        _views.Verify(views => views.CreateViewAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<ViewCreate>(), It.IsAny<AuditActor>()), Times.Never);
    }

    [Fact]
    public async Task Provision_AMissingProjectOfADeletedOrganization_IsNotCreated()
    {
        _access.Setup(access => access.GetAccessPointAsync(Target.Organization)).ReturnsAsync(new AccessPoint
        {
            Key = Target.Organization,
            AccessMap = new Dictionary<string, AccountRole> { [OwnerId] = AccountRole.Owner },
            Deletion = Notice(DeletionTargetKind.Organization),
        });

        (await Should.ThrowAsync<DataSetException>(() => Provision())).Message.ShouldContain("the organization 'fabrikam' was deleted");

        _access.Verify(access => access.CreateAccessPointAsync(It.IsAny<AccessPointCreate>(), It.IsAny<AccessCaller>()), Times.Never);
    }

    // Deleted in the meantime: what the access model and the view registry answer is wrong input, not a crash.
    [Fact]
    public async Task Provision_ATargetDeletedInTheMeantime_IsWrongInput()
    {
        _access.Setup(access => access.CreateAccessPointAsync(It.IsAny<AccessPointCreate>(), It.IsAny<AccessCaller>()))
            .ThrowsAsync(new TargetDeletedException(Notice(DeletionTargetKind.Organization)));

        (await Should.ThrowAsync<DataSetException>(() => Provision())).Message.ShouldContain("the organization 'fabrikam' was deleted");

        _access.Setup(access => access.CreateAccessPointAsync(It.IsAny<AccessPointCreate>(), It.IsAny<AccessCaller>()))
            .ThrowsAsync(new ConflictException("The access point exists.", ErrorCodes.AccessPointExists));
        _access.SetupSequence(access => access.GetAccessPointAsync(Target.ProjectKey))
            .ReturnsAsync((AccessPoint?)null)
            .ReturnsAsync(new AccessPoint
            {
                Key = Target.ProjectKey,
                AccessMap = new Dictionary<string, AccountRole> { [OwnerId] = AccountRole.Owner },
                Deletion = Notice(DeletionTargetKind.Project),
            });

        (await Should.ThrowAsync<DataSetException>(() => Provision())).Message.ShouldContain("the project 'fabrikam.invoicing-suite' was deleted");

        _access.Setup(access => access.GetAccessPointAsync(Target.ProjectKey)).ReturnsAsync((AccessPoint?)null);
        _access.Setup(access => access.CreateAccessPointAsync(It.IsAny<AccessPointCreate>(), It.IsAny<AccessCaller>()))
            .ReturnsAsync(new AccessPoint { Key = Target.ProjectKey, AccessMap = new Dictionary<string, AccountRole>() });
        _views.Setup(views => views.CreateViewAsync(Target.Organization, Target.Project, It.IsAny<ViewCreate>(), AuditActor.System))
            .ThrowsAsync(new TargetDeletedException(Notice(DeletionTargetKind.View), asConflict: true));

        (await Should.ThrowAsync<DataSetException>(() => Provision())).Message.ShouldContain("the view 'preview' of the project 'fabrikam.invoicing-suite' was deleted");

        _views.Setup(views => views.CreateViewAsync(Target.Organization, Target.Project, It.IsAny<ViewCreate>(), AuditActor.System))
            .ThrowsAsync(new ConflictException("The view was changed concurrently.", ErrorCodes.Conflict));

        (await Should.ThrowAsync<DataSetException>(() => Provision())).Message.ShouldBe("The view was changed concurrently.");
    }

    private static DeletionNotice Notice(DeletionTargetKind kind) => new()
    {
        Kind = kind,
        Organization = Target.Organization,
        Project = kind == DeletionTargetKind.Organization ? null : Target.Project,
        View = kind == DeletionTargetKind.View ? Target.View : null,
        DeletionId = "d1",
        DeletedAt = new DateTimeOffset(2026, 12, 6, 10, 0, 0, TimeSpan.Zero),
        DeletedBy = AuditActor.Account("ada"),
        PurgeAfter = new DateTimeOffset(2026, 12, 20, 10, 0, 0, TimeSpan.Zero),
    };

    private DataSetProvisioner Provisioner()
    {
        return new DataSetProvisioner(_access.Object, _views.Object, NullLogger<DataSetProvisioner>.Instance);
    }

    private Task<DataSetProvisioning> Provision()
    {
        return Provisioner().ProvisionAsync(Target, Owner, "The invoices.", "A preview.", dryRun: false, TestContext.Current.CancellationToken);
    }
}
