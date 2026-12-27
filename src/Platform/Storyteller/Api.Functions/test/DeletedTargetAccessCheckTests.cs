using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Api.ConditionalReads;
using _42.Platform.Storyteller.Api.ErrorHandling;
using _42.Platform.Storyteller.Api.Exhibitions;
using _42.Platform.Storyteller.Api.Models;
using _42.Platform.Storyteller.Api.Security;
using _42.Platform.Storyteller.Deleting;
using _42.Platform.Storyteller.Transferring;

using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;

namespace _42.Platform.Storyteller.Api.Functions.UnitTests;

// The deleted-target gate of the access checks (spec 424-390, section 14): after the role, or the machine, a deleted
// organization or project answers 404 OrganizationDeleted or ProjectDeleted to users and a bare 401 to machines, in every
// build; a deleted view answers 404 ViewDeleted to both, without who deleted it for a machine. Users read the stamps fresh,
// machines may take a copy of up to a minute; the check of a view reuses the state of the request's access check. The
// gate fails closed, and the API's own registrations give it the Cosmos DB reader.
public class DeletedTargetAccessCheckTests
{
    private const string Organization = "acme";
    private const string Project = "web";
    private const string View = "beta";

    // A legacy dotted project of the organization, and the route that names its key through a dotted organization: neither
    // is a name (424-241).
    private const string DottedProject = "web.x";
    private const string DottedOrganization = "acme.web";
    private const string ProjectOfDottedOrganization = "x";

    public static TheoryData<string> ProjectChecks => new(RouteCheckCalls.Keys);

    // The checks that take the organization and the project of a route; the other one takes an access point key.
    public static TheoryData<string> NamedProjectChecks => new(RouteCheckCalls.Keys.Where(check => check != "user key"));

    // Debug builds (DEV_AUTH) skip the role check of users, never the gate.
    private static bool DevAuth => HttpRequestDataExtensions.IsDevelopmentAuthentication;

    // Every check of a project, for the organization and project of a route.
    private static IReadOnlyDictionary<string, Func<TestHttpRequestData, IAccessService, string, string, Task>> RouteCheckCalls { get; } =
        new Dictionary<string, Func<TestHttpRequestData, IAccessService, string, string, Task>>(StringComparer.Ordinal)
        {
            ["project"] = (request, access, organization, project) => request.CheckAccessToProjectAsync(access, organization, project, AccountRole.Reader, MachineScope.AnnotationRead),
            ["project metadata"] = (request, access, organization, project) => request.CheckAccessToProjectMetadataAsync(access, organization, project, AccountRole.Reader, MachineScope.AnnotationRead),
            ["annotation"] = (request, access, organization, project) => request.CheckAccessToAnnotationAsync(access, organization, project, "sbt.a", AccountRole.Reader, MachineScope.AnnotationRead),
            ["annotations"] = (request, access, organization, project) => request.CheckAccessToAnnotationsAsync(access, organization, project, ["sbt.a"], AccountRole.Reader, MachineScope.AnnotationRead),
            ["user project"] = (request, access, organization, project) => request.CheckUserAccessToProjectAsync(access, organization, project, AccountRole.Reader),
            ["user key"] = (request, access, organization, project) => request.CheckUserAccessToAsync(access, $"{organization}.{project}", AccountRole.Reader),
        };

    // Every check of a project, for the project web of acme.
    private static IReadOnlyDictionary<string, Func<TestHttpRequestData, IAccessService, Task>> ProjectCheckCalls { get; } =
        RouteCheckCalls.ToDictionary(
            pair => pair.Key,
            pair => (Func<TestHttpRequestData, IAccessService, Task>)((request, access) => pair.Value(request, access, Organization, Project)),
            StringComparer.Ordinal);

    // Every check of a project, of a deleted organization and of a deleted project: 404 with the deletion, read fresh once.
    [Theory]
    [MemberData(nameof(ProjectChecks))]
    public async Task UserCheckOfAProject_OfADeletedOrganizationOrProject_IsNotFoundWithTheDeletion(string check)
    {
        foreach (var (deletions, kind) in new[]
        {
            (new DeletedTargets().Organization(Organization), DeletionTargetKind.Organization),
            (new DeletedTargets().Project(Organization, Project), DeletionTargetKind.Project),
            (new DeletedTargets().Organization(Organization).Project(Organization, Project), DeletionTargetKind.Organization),
        })
        {
            var request = TestRequests.User(services: deletions.Services());

            var refusal = await Should.ThrowAsync<TargetDeletedException>(() => ProjectCheckCalls[check](request, new RoleAccess(AccountRole.Owner)));

            refusal.Notice.Kind.ShouldBe(kind, check);
            refusal.ErrorCode.ShouldBe(kind == DeletionTargetKind.Organization ? ErrorCodes.OrganizationDeleted : ErrorCodes.ProjectDeleted);
            refusal.IncludesActor.ShouldBeTrue();
            var answer = ErrorResponseMapping.ToActionResult(refusal).ShouldBeOfType<ObjectResult>();
            answer.StatusCode.ShouldBe(404);
            var details = answer.Value.ShouldBeOfType<ErrorResponse>().Details.ShouldBeOfType<DeletedTargetDetails>();
            details.DeletedBy.ShouldBe(DeletedTargets.DeletedBy);
            details.PurgeAfter.ShouldBe(DeletedTargets.PurgeAfter);
            deletions.Reads.ShouldBe([new DeletionRead(Organization, Project, AllowCached: false)]);
        }
    }

    // The checks of an organization read the organization alone: its own stamp refuses, a deleted project of it does not.
    [Fact]
    public async Task UserCheckOfAnOrganization_ReadsTheOrganizationsStampOnly()
    {
        var access = new RoleAccess(AccountRole.Owner);
        var deleted = new DeletedTargets().Organization(Organization);

        var byKey = await Should.ThrowAsync<TargetDeletedException>(() => TestRequests.User(services: deleted.Services()).CheckUserAccessToAsync(access, Organization, AccountRole.Administrator));
        var byName = await Should.ThrowAsync<TargetDeletedException>(() => TestRequests.User(services: deleted.Services()).CheckUserAccessToOrganizationAsync(access, Organization, AccountRole.Administrator));

        byKey.ErrorCode.ShouldBe(ErrorCodes.OrganizationDeleted);
        byName.ErrorCode.ShouldBe(ErrorCodes.OrganizationDeleted);
        deleted.Reads.ShouldBe([new DeletionRead(Organization, null, false), new DeletionRead(Organization, null, false)]);

        var projectDeleted = new DeletedTargets().Project(Organization, Project);
        await TestRequests.User(services: projectDeleted.Services()).CheckUserAccessToAsync(access, Organization, AccountRole.Administrator);
        await TestRequests.User(services: projectDeleted.Services()).CheckUserAccessToOrganizationAsync(access, Organization, AccountRole.Administrator);
        projectDeleted.Reads.ShouldAllBe(read => read.Project == null);
    }

    // A key splits at its first dot, as the deletion service splits it: a legacy dotted project keeps its dots.
    [Fact]
    public async Task UserCheckOfAKey_OfALegacyDottedProject_ReadsThatProject()
    {
        var deletions = new DeletedTargets().Project(Organization, "web.legacy");

        var refusal = await Should.ThrowAsync<TargetDeletedException>(
            () => TestRequests.User(services: deletions.Services()).CheckUserAccessToAsync(new RoleAccess(AccountRole.Owner), "acme.web.legacy", AccountRole.Administrator));

        refusal.Notice.Project.ShouldBe("web.legacy");
        deletions.Reads.ShouldBe([new DeletionRead(Organization, "web.legacy", false)]);
    }

    // A dotted organization or project of a route is no name (400 InvalidName, 424-241), whoever asks: the gate never reads
    // the stamps of a missing organization acme.web, nor those of the legacy project its key would name.
    [Theory]
    [MemberData(nameof(NamedProjectChecks))]
    public async Task CheckOfADottedOrganizationOrProject_IsRefusedByNameBeforeTheStampsAreRead(string check)
    {
        var deletions = new DeletedTargets().Project(Organization, DottedProject);

        foreach (var (organization, project) in new[] { (Organization, DottedProject), (DottedOrganization, ProjectOfDottedOrganization) })
        {
            foreach (var request in new[] { TestRequests.User(services: deletions.Services()), Machine(deletions.Services(), organization, project) })
            {
                var refusal = await Should.ThrowAsync<InvalidInputException>(() => RouteCheckCalls[check](request, new RoleAccess(AccountRole.Owner), organization, project));

                refusal.ErrorCode.ShouldBe(ErrorCodes.InvalidName, check);
            }
        }

        deletions.Reads.ShouldBeEmpty(check);
    }

    [Fact]
    public async Task UserCheckOfADottedOrganizationName_IsRefusedByNameBeforeTheStampsAreRead()
    {
        var deletions = new DeletedTargets().Project(Organization, Project);

        var refusal = await Should.ThrowAsync<InvalidInputException>(
            () => TestRequests.User(services: deletions.Services()).CheckUserAccessToOrganizationAsync(new RoleAccess(AccountRole.Owner), $"{Organization}.{Project}", AccountRole.Reader));

        refusal.ErrorCode.ShouldBe(ErrorCodes.InvalidName);
        deletions.Reads.ShouldBeEmpty();
    }

    // The role first (D5): a member without the role is refused as before, and the stamps are not read. Debug builds skip
    // the role, never the gate, so there the same request learns of the deletion.
    [Fact]
    public async Task UserWithoutTheRole_OnADeletedProject_IsDeniedWithoutReadingTheStamps()
    {
        var deletions = new DeletedTargets().Project(Organization, Project);

        using (UserRoleChecks.Enforce())
        {
            var request = TestRequests.User(services: deletions.Services());
            await Should.ThrowAsync<AccessDeniedException>(() => request.CheckUserAccessToProjectAsync(new RoleAccess(AccountRole.Reader), Organization, Project, AccountRole.Administrator));
        }

        deletions.Reads.ShouldBeEmpty();

        var unenforced = TestRequests.User(services: deletions.Services());
        var check = () => unenforced.CheckUserAccessToProjectAsync(new RoleAccess(AccountRole.Reader), Organization, Project, AccountRole.Administrator);

        if (DevAuth)
        {
            (await Should.ThrowAsync<TargetDeletedException>(check)).ErrorCode.ShouldBe(ErrorCodes.ProjectDeleted);
        }
        else
        {
            await Should.ThrowAsync<AccessDeniedException>(check);
        }
    }

    // A machine of a deleted organization or project is refused as one that is gone (a bare 401), whatever its scopes; it
    // may read the stamps from a copy of up to a minute.
    [Theory]
    [MemberData(nameof(ProjectChecks))]
    public async Task MachineCheck_OfADeletedOrganizationOrProject_IsUnauthorized(string check)
    {
        if (check.StartsWith("user", StringComparison.Ordinal))
        {
            // the user checks refuse every machine before the gate
            await Should.ThrowAsync<AccessDeniedException>(() => ProjectCheckCalls[check](Machine(new DeletedTargets().Organization(Organization).Services()), new RoleAccess(AccountRole.None)));
            return;
        }

        foreach (var deletions in new[] { new DeletedTargets().Organization(Organization), new DeletedTargets().Project(Organization, Project) })
        {
            var request = Machine(deletions.Services());

            await Should.ThrowAsync<SecurityTokenException>(() => ProjectCheckCalls[check](request, new RoleAccess(AccountRole.None)));

            deletions.Reads.ShouldBe([new DeletionRead(Organization, Project, AllowCached: true)]);
        }
    }

    // The machines of an active project pass, also with a deleted view of it: the view is refused by its own check.
    [Fact]
    public async Task MachineCheck_OfAProjectWithADeletedView_Passes()
    {
        var deletions = new DeletedTargets().View(Organization, Project, View);

        await Machine(deletions.Services()).CheckAccessToProjectAsync(new RoleAccess(AccountRole.None), Organization, Project, AccountRole.Reader, MachineScope.AnnotationRead);

        deletions.Reads.ShouldHaveSingleItem().AllowCached.ShouldBeTrue();
    }

    // The check of a view after the access check of its project uses that state: one read for both. A user learns who
    // deleted it.
    [Fact]
    public async Task ViewCheck_AfterTheAccessCheck_UsesItsState()
    {
        var deletions = new DeletedTargets().View(Organization, Project, View);
        var request = TestRequests.User(services: deletions.Services());

        await request.CheckAccessToProjectAsync(new RoleAccess(AccountRole.Reader), Organization, Project, AccountRole.Reader, MachineScope.AnnotationRead);
        await request.EnsureViewActiveAsync(Organization, Project, "default");
        var refusal = await Should.ThrowAsync<TargetDeletedException>(() => request.EnsureViewActiveAsync(Organization, Project, View));

        refusal.ErrorCode.ShouldBe(ErrorCodes.ViewDeleted);
        refusal.Notice.View.ShouldBe(View);
        refusal.IncludesActor.ShouldBeTrue();
        deletions.Reads.ShouldHaveSingleItem();
    }

    // A machine gets the 404 of a deleted view without who deleted it.
    [Fact]
    public async Task ViewCheck_OfAMachine_IsNotFoundWithoutWhoDeletedIt()
    {
        var deletions = new DeletedTargets().View(Organization, Project, View);
        var request = Machine(deletions.Services());

        await request.CheckAccessToProjectAsync(new RoleAccess(AccountRole.None), Organization, Project, AccountRole.Reader, MachineScope.AnnotationRead);
        var refusal = await Should.ThrowAsync<TargetDeletedException>(() => request.EnsureViewActiveAsync(Organization, Project, $" {View} "));

        refusal.IncludesActor.ShouldBeFalse();
        var answer = ErrorResponseMapping.ToActionResult(refusal).ShouldBeOfType<ObjectResult>();
        answer.StatusCode.ShouldBe(404);
        var details = answer.Value.ShouldBeOfType<ErrorResponse>().Details.ShouldBeOfType<DeletedTargetDetails>();
        details.DeletedBy.ShouldBeNull();
        details.View.ShouldBe(View);
    }

    // Without an access check of the project (or after one of another project), the view's check reads the state itself,
    // and answers for a deleted organization or project as the access check would.
    [Fact]
    public async Task ViewCheck_WithoutTheAccessCheckOfItsProject_ReadsTheState()
    {
        var deletions = new DeletedTargets().View(Organization, "other", View).Project(Organization, "gone");
        var user = TestRequests.User(services: deletions.Services());

        await user.CheckAccessToProjectAsync(new RoleAccess(AccountRole.Reader), Organization, Project, AccountRole.Reader, MachineScope.AnnotationRead);
        await user.EnsureViewActiveAsync(Organization, Project, View);
        (await Should.ThrowAsync<TargetDeletedException>(() => user.EnsureViewActiveAsync(Organization, "other", View))).ErrorCode.ShouldBe(ErrorCodes.ViewDeleted);
        (await Should.ThrowAsync<TargetDeletedException>(() => user.EnsureViewActiveAsync(Organization, "gone", View))).ErrorCode.ShouldBe(ErrorCodes.ProjectDeleted);
        await Should.ThrowAsync<SecurityTokenException>(() => Machine(deletions.Services()).EnsureViewActiveAsync(Organization, "gone", View));

        deletions.Reads.ShouldBe(
        [
            new DeletionRead(Organization, Project, false),
            new DeletionRead(Organization, "other", false),
            new DeletionRead(Organization, "gone", false),
            new DeletionRead(Organization, "gone", true),
        ]);
    }

    // D16: a host without the reader fails the request (500) rather than serving a deleted target.
    [Fact]
    public async Task Gate_WithoutTheReader_FailsClosed()
    {
        using var services = new ServiceCollection().BuildServiceProvider();

        await Should.ThrowAsync<InvalidOperationException>(
            () => TestRequests.User(services: services).CheckAccessToProjectAsync(new RoleAccess(AccountRole.Owner), Organization, Project, AccountRole.Reader, MachineScope.AnnotationRead));
        await Should.ThrowAsync<InvalidOperationException>(
            () => Machine(services).CheckAccessToProjectAsync(new RoleAccess(AccountRole.None), Organization, Project, AccountRole.Reader, MachineScope.AnnotationRead));
        await Should.ThrowAsync<InvalidOperationException>(
            () => TestRequests.User(services: services).EnsureViewActiveAsync(Organization, Project, View));
    }

    // The API's registrations, in the order of Program.cs, give the gate the Cosmos DB reader, one per instance, so its
    // copies for machines are shared by the instance's requests.
    [Fact]
    public void ApiRegistrations_ResolveTheCosmosDbReader()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>()).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddCosmosDbAnnotations(configuration, "cosmos");
        services.AddConditionalReads(configuration);
        services.AddExhibition(configuration);
        services.AddViewTransfers(configuration);

        services.Last(descriptor => descriptor.ServiceType == typeof(IDeletionStateReader)).Lifetime.ShouldBe(ServiceLifetime.Singleton);

        using var provider = services.BuildServiceProvider();
        var reader = provider.GetRequiredService<IDeletionStateReader>();

        reader.ShouldBeOfType<CosmosDeletionStateReader>();
        provider.GetRequiredService<IDeletionStateReader>().ShouldBeSameAs(reader);
    }

    // A machine whose credentials were issued for the project (424-241).
    private static TestHttpRequestData Machine(IServiceProvider services, string organization = Organization, string project = Project)
    {
        return TestRequests.Machine(services: services, organization: organization, project: project);
    }
}
