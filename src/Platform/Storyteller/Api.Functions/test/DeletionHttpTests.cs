using System.Security.Claims;

using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Api.ErrorHandling;
using _42.Platform.Storyteller.Api.Exhibitions;
using _42.Platform.Storyteller.Api.Models;
using _42.Platform.Storyteller.Api.Security;
using _42.Platform.Storyteller.Api.V1;
using _42.Platform.Storyteller.Deleting;

using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

namespace _42.Platform.Storyteller.Api.Functions.UnitTests;

// The lifecycle routes of an organization and a project (spec 424-390, 13 and 16). The changes (delete, restore, purge)
// are for the person alone, checked in this order: a user (machines 403), no actor (403 ActorRestricted), the Owner of the
// organization, or of the project or its organization (403), the exhibition (409, delete and purge), the typed key (400
// ConfirmationRequired) and a recent sign-in (401 StepUpRequired). The reads are for users, through an actor too. The role
// checks run as in a Release build in either build (UserRoleChecks.Enforce); machines, actors, the confirmation and the
// step-up are checked in every build.
public class DeletionHttpTests
{
    private const string Organization = "acme";
    private const string Project = "acme.web";

    private static readonly string[] Changes = ["delete", "restore", "purge"];

    private static readonly string[] Everything = ["preview", "delete", "deletion", "deletions", "restore", "purge"];

    private static bool DevAuth => HttpRequestDataExtensions.IsDevelopmentAuthentication;

    // The Owner of the project and the Owner of its organization manage a project; the Owner of an organization manages it.
    [Theory]
    [InlineData("delete", Project, Project)]
    [InlineData("delete", Project, Organization)]
    [InlineData("delete", Organization, Organization)]
    [InlineData("restore", Project, Project)]
    [InlineData("restore", Project, Organization)]
    [InlineData("restore", Organization, Organization)]
    [InlineData("purge", Project, Project)]
    [InlineData("purge", Project, Organization)]
    [InlineData("purge", Organization, Organization)]
    public async Task Change_ByAnOwner_ReachesTheServiceWithTheCaller(string change, string key, string ownerOf)
    {
        using var roleChecks = UserRoleChecks.Enforce();
        var (http, deletions, reads) = Create(new() { [ownerOf] = AccountRole.Owner });

        var result = await ChangeAsync(http, change, Request(change, key), key);

        deletions.Calls.ShouldBe([$"{change}:{key}:{TestRequests.UserId}"]);
        deletions.LastCaller!.Actor.ShouldBe(AuditActor.Account(TestRequests.UserId, "Ada"));
        reads.AccountReads.ShouldBe(1);

        if (change == "restore")
        {
            result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<AccessPoint>().Key.ShouldBe(key);
        }
        else
        {
            var accepted = result.ShouldBeOfType<AcceptedResult>();
            accepted.StatusCode.ShouldBe(202);
            accepted.Value.ShouldBeOfType<AccessPointDeletion>().Key.ShouldBe(key);
        }
    }

    [Theory]
    [InlineData(Project, Project)]
    [InlineData(Project, Organization)]
    [InlineData(Organization, Organization)]
    public async Task Preview_ByAnOwner_ReachesTheService(string key, string ownerOf)
    {
        using var roleChecks = UserRoleChecks.Enforce();
        var (http, deletions, _) = Create(new() { [ownerOf] = AccountRole.Owner });

        var result = await http.GetAccessPointDeletionPreview(TestRequests.User(), key);

        result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<DeletionPreview>().Key.ShouldBe(key);
        deletions.Calls.ShouldBe([$"preview:{key}"]);
    }

    // Every role below Owner, on the project and on its organization alike, is refused before the service: an
    // Administrator manages members but deletes nothing.
    [Theory]
    [InlineData(AccountRole.Administrator)]
    [InlineData(AccountRole.ContributorWithSecrets)]
    [InlineData(AccountRole.Contributor)]
    [InlineData(AccountRole.Reader)]
    [InlineData(AccountRole.None)]
    public async Task EveryRouteOfTheOwners_RefusesTheOtherRoles(AccountRole role)
    {
        using var roleChecks = UserRoleChecks.Enforce();

        foreach (var function in new[] { "preview", "delete", "restore", "purge" })
        {
            var (http, deletions, _) = Create(new() { [Organization] = role, [Project] = role });

            var project = await Should.ThrowAsync<AccessDeniedException>(() => CallAsync(http, function, Request(function, Project), Project));
            var organization = await Should.ThrowAsync<AccessDeniedException>(() => CallAsync(http, function, Request(function, Organization), Organization));

            project.Message.ShouldBe($"No Owner access to '{Project}' or to its organization '{Organization}'.", function);
            organization.Message.ShouldBe($"No Owner access to '{Organization}'.", function);
            ShouldBeForbiddenWithoutDetails(project);
            deletions.Calls.ShouldBeEmpty(function);
        }
    }

    // The Owner of a project manages that project only: not its organization, not a sibling, not another organization's.
    [Theory]
    [InlineData(Organization)]
    [InlineData("acme.api")]
    [InlineData("globex.web")]
    [InlineData("globex")]
    public async Task TheOwnerOfAProject_ManagesNothingElse(string key)
    {
        using var roleChecks = UserRoleChecks.Enforce();

        foreach (var function in new[] { "preview", "delete", "restore", "purge" })
        {
            var (http, deletions, _) = Create(new() { [Project] = AccountRole.Owner, ["globex.api"] = AccountRole.Owner });

            await Should.ThrowAsync<AccessDeniedException>(() => CallAsync(http, function, Request(function, key), key));
            deletions.Calls.ShouldBeEmpty(function);
        }
    }

    // A key with an empty part names no access point anyone owns.
    [Theory]
    [InlineData(".web")]
    [InlineData("acme.")]
    [InlineData(".")]
    public async Task AKeyWithAnEmptyPart_IsRefused(string key)
    {
        using var roleChecks = UserRoleChecks.Enforce();
        var (http, deletions, reads) = Create(new() { [Organization] = AccountRole.Owner });

        await Should.ThrowAsync<AccessDeniedException>(() => http.DeleteAccessPoint(Request("delete", key), key));

        deletions.Calls.ShouldBeEmpty();
        reads.AccountReads.ShouldBe(0);
    }

    // Machines are refused every lifecycle route in every build, whatever their kind and credentials carry, before the
    // account is read.
    [Theory]
    [InlineData(null)]
    [InlineData(MachineCredentialKind.ApiKey)]
    [InlineData(MachineCredentialKind.Certificate)]
    [InlineData(MachineCredentialKind.CertificateAndApiKey)]
    [InlineData(MachineCredentialKind.ClientCredentials)]
    [InlineData(MachineCredentialKind.Federated)]
    public async Task Machines_AreRefusedOnEveryRoute(MachineCredentialKind? kind)
    {
        foreach (var function in Everything)
        {
            var (http, deletions, reads) = Create(new() { [Organization] = AccountRole.Owner });
            var machine = TestRequests.Machine(method: MethodOf(function), credentialKind: kind, mtls: kind is MachineCredentialKind.Certificate or MachineCredentialKind.CertificateAndApiKey);
            machine.Query[Definitions.Parameters.Confirm] = Project;
            var carriesEverything = UserOnlyRoutes.Machine(MethodOf(function));
            carriesEverything.Query[Definitions.Parameters.Confirm] = Project;

            await UserOnlyRoutes.ShouldRefuseMachineAsync(() => CallAsync(http, function, machine, Project));
            await UserOnlyRoutes.ShouldRefuseMachineAsync(() => CallAsync(http, function, carriesEverything, Project));
            deletions.Calls.ShouldBeEmpty(function);
            reads.AccountReads.ShouldBe(0, function);
        }
    }

    // Any actor, whatever its restrictions (the MCP server with none, NoSecretReveal or ReadOnly), is refused the changes
    // with ActorRestricted in every build, before the role is read.
    [Theory]
    [InlineData]
    [InlineData(ActorRestrictions.NoSecretReveal)]
    [InlineData(ActorRestrictions.ReadOnly)]
    [InlineData(ActorRestrictions.ReadOnly, ActorRestrictions.NoSecretReveal)]
    public async Task Changes_ThroughAnyActor_AreActorRestricted(params string[] restrictions)
    {
        foreach (var change in Changes)
        {
            var (http, deletions, reads) = Create(new() { [Organization] = AccountRole.Owner });
            var request = Confirmed(TestRequests.DelegatedUser(restrictions, MethodOf(change)), Project);

            var exception = await Should.ThrowAsync<AccessDeniedException>(() => ChangeAsync(http, change, request, Project));

            exception.ErrorCode.ShouldBe(ErrorCodes.ActorRestricted, change);
            exception.Message.ShouldBe(ActorRefusedOperations.Message, change);
            ErrorResponseMapping.ToActionResult(exception).ShouldBeOfType<ObjectResult>().StatusCode.ShouldBe(403);
            deletions.Calls.ShouldBeEmpty(change);
            reads.AccountReads.ShouldBe(0, change);
        }
    }

    // The reads are open to actors: what a delete would remove, a deletion and the open deletions.
    [Fact]
    public async Task Reads_ThroughAnActor_ReachTheService()
    {
        using var roleChecks = UserRoleChecks.Enforce();
        var (http, deletions, _) = Create(new() { [Organization] = AccountRole.Owner });
        string[] restrictions = [ActorRestrictions.ReadOnly, ActorRestrictions.NoSecretReveal];

        (await http.GetAccessPointDeletionPreview(TestRequests.DelegatedUser(restrictions), Project)).ShouldBeOfType<OkObjectResult>();
        (await http.GetAccessPointDeletion(TestRequests.DelegatedUser(restrictions), Project)).ShouldBeOfType<OkObjectResult>();
        (await http.GetDeletions(TestRequests.DelegatedUser(restrictions))).ShouldBeOfType<OkObjectResult>();

        deletions.Calls.ShouldBe([$"preview:{Project}", $"deletion:{Project}:latest:{TestRequests.UserId}", $"deletions:{TestRequests.UserId}"]);
    }

    // A sign-in that is not recent is refused with the step-up in every build, after the typed key, so a client that asks
    // for a new sign-in has a confirmed request to send again.
    [Fact]
    public async Task Changes_WithAStaleSignIn_RequireAStepUp_AfterTheConfirmation()
    {
        foreach (var change in Changes)
        {
            var (http, deletions, _) = Create(new() { [Organization] = AccountRole.Owner });

            await UserOnlyRoutes.ShouldRequireStepUpAsync(() => ChangeAsync(http, change, Request(change, Project).WithSignIn(TestRequests.StaleSignIn), Project));
            var unconfirmed = await Should.ThrowAsync<InvalidInputException>(() => ChangeAsync(http, change, TestRequests.User(MethodOf(change)).WithSignIn(TestRequests.StaleSignIn), Project));

            unconfirmed.ErrorCode.ShouldBe(ErrorCodes.ConfirmationRequired, change);
            deletions.Calls.ShouldBeEmpty(change);
        }
    }

    // The typed key must be the normalized key exactly: missing, empty, another key or another casing are refused.
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("acme.webx")]
    [InlineData("ACME.WEB")]
    [InlineData(" acme.web")]
    [InlineData(Organization)]
    public async Task Changes_WithoutTheTypedKey_AreConfirmationRequired(string? confirm)
    {
        foreach (var change in Changes)
        {
            var (http, deletions, _) = Create(new() { [Organization] = AccountRole.Owner });
            var request = TestRequests.User(MethodOf(change));

            if (confirm is not null)
            {
                request.Query[Definitions.Parameters.Confirm] = confirm;
            }

            var exception = await Should.ThrowAsync<InvalidInputException>(() => ChangeAsync(http, change, request, Project));

            exception.ErrorCode.ShouldBe(ErrorCodes.ConfirmationRequired, change);
            exception.Message.ShouldContain($"'{Project}'", customMessage: change);
            ErrorResponseMapping.ToActionResult(exception).ShouldBeOfType<ObjectResult>().StatusCode.ShouldBe(400);
            deletions.Calls.ShouldBeEmpty(change);
        }
    }

    // The key of the route is trimmed and lower-cased; the confirmation names it so.
    [Fact]
    public async Task Changes_ConfirmTheNormalizedKey()
    {
        foreach (var change in Changes)
        {
            var (http, deletions, _) = Create(new() { [Organization] = AccountRole.Owner });

            await ChangeAsync(http, change, Request(change, Project), " ACME.Web ");

            deletions.Calls.ShouldBe([$"{change}:{Project}:{TestRequests.UserId}"]);
        }
    }

    // The exhibition's organization and project are not deleted or purged while the deployment offers them, before the
    // confirmation and the step-up; a restore and the organization's other projects are not protected.
    [Theory]
    [InlineData(Organization)]
    [InlineData(Project)]
    public async Task DeleteAndPurge_OfTheExhibition_AreExhibitionInUse(string key)
    {
        foreach (var change in new[] { "delete", "purge" })
        {
            var (http, deletions, _) = Create(new() { [Organization] = AccountRole.Owner }, Exhibition());

            var exception = await Should.ThrowAsync<ConflictException>(() => ChangeAsync(http, change, TestRequests.User(MethodOf(change)).WithSignIn(TestRequests.StaleSignIn), key));

            exception.ErrorCode.ShouldBe(ErrorCodes.ExhibitionInUse, change);
            exception.Message.ShouldBe(ExhibitionDeletionProtection.Reason, change);
            ErrorResponseMapping.ToActionResult(exception).ShouldBeOfType<ObjectResult>().StatusCode.ShouldBe(409);
            deletions.Calls.ShouldBeEmpty(change);
        }

        var (restoring, restored, _) = Create(new() { [Organization] = AccountRole.Owner }, Exhibition());
        await restoring.RestoreAccessPoint(Request("restore", key), key);
        restored.Calls.ShouldBe([$"restore:{key}:{TestRequests.UserId}"]);
    }

    [Fact]
    public async Task DeleteAndPurge_OfAnotherProjectOfTheExhibitionsOrganization_ReachTheService()
    {
        var (http, deletions, _) = Create(new() { [Organization] = AccountRole.Owner }, Exhibition());

        await http.DeleteAccessPoint(Request("delete", "acme.api"), "acme.api");
        await http.PurgeAccessPoint(Request("purge", "acme.api"), "acme.api");

        deletions.Calls.ShouldBe([$"delete:acme.api:{TestRequests.UserId}", $"purge:acme.api:{TestRequests.UserId}"]);
    }

    // What a new sign-in cannot fix comes first: the machine, the actor, the role, the exhibition and the typed key, then
    // the step-up; each request below fails the one check and every later one.
    [Fact]
    public async Task Checks_RunInTheirOrder()
    {
        using var roleChecks = UserRoleChecks.Enforce();
        var noRole = new Dictionary<string, AccountRole>();
        var owner = new Dictionary<string, AccountRole> { [Organization] = AccountRole.Owner };

        await UserOnlyRoutes.ShouldRefuseMachineAsync(() => Create(noRole, Exhibition()).Http.DeleteAccessPoint(UserOnlyRoutes.Machine("DELETE"), Project));

        (await Should.ThrowAsync<AccessDeniedException>(() => Create(noRole, Exhibition()).Http.DeleteAccessPoint(TestRequests.DelegatedUser([], "DELETE").WithSignIn(TestRequests.StaleSignIn), Project)))
            .ErrorCode.ShouldBe(ErrorCodes.ActorRestricted);

        (await Should.ThrowAsync<AccessDeniedException>(() => Create(noRole, Exhibition()).Http.DeleteAccessPoint(TestRequests.User("DELETE").WithSignIn(TestRequests.StaleSignIn), Project)))
            .ErrorCode.ShouldBe(ErrorCodes.AccessDenied);

        (await Should.ThrowAsync<ConflictException>(() => Create(owner, Exhibition()).Http.DeleteAccessPoint(TestRequests.User("DELETE").WithSignIn(TestRequests.StaleSignIn), Project)))
            .ErrorCode.ShouldBe(ErrorCodes.ExhibitionInUse);

        (await Should.ThrowAsync<InvalidInputException>(() => Create(owner).Http.DeleteAccessPoint(TestRequests.User("DELETE").WithSignIn(TestRequests.StaleSignIn), Project)))
            .ErrorCode.ShouldBe(ErrorCodes.ConfirmationRequired);

        await UserOnlyRoutes.ShouldRequireStepUpAsync(() => Create(owner).Http.DeleteAccessPoint(Request("delete", Project).WithSignIn(TestRequests.StaleSignIn), Project));

        var (http, deletions, _) = Create(owner);
        (await http.DeleteAccessPoint(Request("delete", Project), Project)).ShouldBeOfType<AcceptedResult>();
        deletions.Calls.ShouldHaveSingleItem();
    }

    // The routes of the lifecycle never ask whether the target is deleted: the Owner of a deleted organization reads,
    // restores and purges it, though every other route answers it with OrganizationDeleted.
    [Fact]
    public async Task AnOwner_RestoresAndPurgesADeletedOrganization()
    {
        using var roleChecks = UserRoleChecks.Enforce();
        using var services = new ServiceCollection()
            .AddSingleton<IDeletionStateReader>(new EverythingDeleted())
            .BuildServiceProvider();
        var (http, deletions, _) = Create(new() { [Organization] = AccountRole.Owner });

        (await http.GetAccessPointDeletion(TestRequests.User(services: services), Organization)).ShouldBeOfType<OkObjectResult>();
        (await http.RestoreAccessPoint(Confirmed(TestRequests.User("POST", services: services), Organization), Organization)).ShouldBeOfType<OkObjectResult>();
        (await http.PurgeAccessPoint(Confirmed(TestRequests.User("POST", services: services), Organization), Organization)).ShouldBeOfType<AcceptedResult>()
            .Value.ShouldBeOfType<AccessPointDeletion>().PurgeRequestedAt.ShouldNotBeNull();

        deletions.Calls.ShouldBe(
        [
            $"deletion:{Organization}:latest:{TestRequests.UserId}",
            $"restore:{Organization}:{TestRequests.UserId}",
            $"purge:{Organization}:{TestRequests.UserId}",
        ]);
    }

    // Ancestor first: every lifecycle route of a project of a deleted organization answers 404 OrganizationDeleted with the
    // organization's deletion, to the Owner who may restore it.
    [Fact]
    public async Task AProjectOfADeletedOrganization_AnswersOrganizationDeleted()
    {
        using var roleChecks = UserRoleChecks.Enforce();

        foreach (var function in new[] { "preview", "delete", "restore", "purge" })
        {
            var (http, deletions, _) = Create(new() { [Organization] = AccountRole.Owner });
            deletions.Failure = new TargetDeletedException(RecordingDeletions.OrganizationNotice(Organization));

            var exception = await Should.ThrowAsync<TargetDeletedException>(() => CallAsync(http, function, Request(function, Project), Project));

            var result = ErrorResponseMapping.ToActionResult(exception).ShouldBeOfType<ObjectResult>();
            result.StatusCode.ShouldBe(404, function);
            var error = result.Value.ShouldBeOfType<ErrorResponse>();
            error.ErrorCode.ShouldBe(ErrorCodes.OrganizationDeleted, function);
            var details = error.Details.ShouldBeOfType<DeletedTargetDetails>();
            details.Organization.ShouldBe(Organization);
            details.Kind.ShouldBe(DeletionTargetKind.Organization);
            details.DeletedBy.ShouldNotBeNull();
        }
    }

    // Someone who is no member learns nothing: 403 without Details from the role check of the changes and the preview,
    // and 404 without Details when the service finds no deletion the caller may read.
    [Fact]
    public async Task ANonMember_GetsNoDetails_OnAnyRoute()
    {
        using var roleChecks = UserRoleChecks.Enforce();

        foreach (var function in new[] { "preview", "delete", "restore", "purge" })
        {
            var (http, deletions, _) = Create(new());
            deletions.Failure = new TargetDeletedException(RecordingDeletions.ProjectNotice(Organization, "web"));

            var exception = await Should.ThrowAsync<AccessDeniedException>(() => CallAsync(http, function, Request(function, Project), Project));

            ShouldBeForbiddenWithoutDetails(exception);
            deletions.Calls.ShouldBeEmpty(function);
        }

        var (reading, readings, _) = Create(new());
        readings.HasNoDeletion = true;

        var missing = await Should.ThrowAsync<NotFoundException>(() => reading.GetAccessPointDeletion(TestRequests.User(), Project));

        var answer = ErrorResponseMapping.ToActionResult(missing).ShouldBeOfType<ObjectResult>();
        answer.StatusCode.ShouldBe(404);
        answer.Value.ShouldBeOfType<ErrorResponse>().Details.ShouldBeNull();
        answer.Value.ShouldBeOfType<ErrorResponse>().ErrorCode.ShouldBe(ErrorCodes.NotFound);
    }

    // The service decides who reads a deletion: the route hands it the normalized key, the id of the query and the caller's
    // own account.
    [Theory]
    [InlineData(null, "latest")]
    [InlineData("", "latest")]
    [InlineData(" 0193a6f2c1d47a3b9e8f001122334455 ", RecordingDeletions.DeletionId)]
    public async Task GetAccessPointDeletion_HandsTheKeyTheIdAndTheCallerToTheService(string? id, string expected)
    {
        var (http, deletions, reads) = Create(new());
        var request = TestRequests.User();

        if (id is not null)
        {
            request.Query[Definitions.Parameters.Id] = id;
        }

        var result = await http.GetAccessPointDeletion(request, " ACME.Web ");

        result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<AccessPointDeletion>().Key.ShouldBe(Project);
        deletions.Calls.ShouldBe([$"deletion:{Project}:{expected}:{TestRequests.UserId}"]);
        reads.AccountReads.ShouldBe(0);
    }

    [Fact]
    public async Task GetDeletions_ListsTheOpenDeletionsOfTheCaller()
    {
        var (http, deletions, _) = Create(new());

        var result = await http.GetDeletions(TestRequests.User());

        result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<DeletionList>().Items.Select(item => item.Key).ShouldBe([Project, Organization]);
        deletions.Calls.ShouldBe([$"deletions:{TestRequests.UserId}"]);
    }

    // A 202 points to the deletion it answers with, for clients that wait for the purge.
    [Theory]
    [InlineData("delete", "https://api.test/api/v1/access/points/acme.web")]
    [InlineData("purge", "https://api.test/api/v1/access/points/acme.web/purge")]
    public async Task DeleteAndPurge_PointToTheDeletion(string change, string url)
    {
        var (http, _, _) = Create(new() { [Organization] = AccountRole.Owner });
        var request = Confirmed(UserAt(url, MethodOf(change)), Project);

        var result = await ChangeAsync(http, change, request, Project);

        result.ShouldBeOfType<AcceptedResult>().Location.ShouldBe($"https://api.test/api/v1/access/points/acme.web/deletion?id={RecordingDeletions.DeletionId}");
    }

    // Debug builds (DEV_AUTH) skip the role only: the actor, the typed key and the step-up still hold.
    [Fact]
    public async Task InDebugBuilds_TheRoleIsSkipped_NothingElse()
    {
        if (!DevAuth)
        {
            return;
        }

        var (http, deletions, reads) = Create(new());

        await http.DeleteAccessPoint(Request("delete", Project), Project);
        (await Should.ThrowAsync<AccessDeniedException>(() => http.DeleteAccessPoint(Confirmed(TestRequests.DelegatedUser([], "DELETE"), Project), Project))).ErrorCode.ShouldBe(ErrorCodes.ActorRestricted);
        (await Should.ThrowAsync<InvalidInputException>(() => http.DeleteAccessPoint(TestRequests.User("DELETE"), Project))).ErrorCode.ShouldBe(ErrorCodes.ConfirmationRequired);
        await UserOnlyRoutes.ShouldRequireStepUpAsync(() => http.DeleteAccessPoint(Request("delete", Project).WithSignIn(TestRequests.StaleSignIn), Project));

        deletions.Calls.ShouldBe([$"delete:{Project}:{TestRequests.UserId}"]);
        reads.AccountReads.ShouldBe(0);
    }

    private static (DeletionHttp Http, RecordingDeletions Deletions, MapAccess Reads) Create(Dictionary<string, AccountRole> map, ExhibitionOptions? exhibition = null)
    {
        var deletions = new RecordingDeletions();
        var (access, reads) = MapAccess.Create(map);
        var protection = new ExhibitionDeletionProtection(new SettableOptionsMonitor<ExhibitionOptions>(exhibition ?? new ExhibitionOptions()));
        return (new DeletionHttp(deletions, access, protection), deletions, reads);
    }

    private static ExhibitionOptions Exhibition()
    {
        return new ExhibitionOptions { Organization = Organization, Project = "web", Owner = "owner-1" };
    }

    // A user's request of the function with a fresh sign-in, confirmed with the key for a change.
    private static TestHttpRequestData Request(string function, string key)
    {
        var request = TestRequests.User(MethodOf(function));
        return Changes.Contains(function) ? Confirmed(request, key) : request;
    }

    private static TestHttpRequestData Confirmed(TestHttpRequestData request, string confirm)
    {
        request.Query[Definitions.Parameters.Confirm] = confirm;
        return request;
    }

    private static TestHttpRequestData UserAt(string url, string method)
    {
        using var services = new ServiceCollection().BuildServiceProvider();
        var (context, request) = FunctionTestDoubles.CreateRequest(services, method: method, url: new Uri(url));
        context.Items[FunctionContextItemKeys.CachedClaims] = new List<Claim> { new("sub", TestRequests.UserId), new("name", "Ada"), new("scp", Scopes.User.Impersonation) };
        context.Items[FunctionContextItemKeys.SignInRecency] = TestRequests.RecentSignIn;
        return request;
    }

    private static string MethodOf(string function)
    {
        return function switch
        {
            "delete" => "DELETE",
            "restore" or "purge" => "POST",
            _ => "GET",
        };
    }

    private static Task<IActionResult> ChangeAsync(DeletionHttp http, string change, TestHttpRequestData request, string key)
    {
        return CallAsync(http, change, request, key);
    }

    private static Task<IActionResult> CallAsync(DeletionHttp http, string function, TestHttpRequestData request, string key)
    {
        return function switch
        {
            "preview" => http.GetAccessPointDeletionPreview(request, key),
            "delete" => http.DeleteAccessPoint(request, key),
            "deletion" => http.GetAccessPointDeletion(request, key),
            "deletions" => http.GetDeletions(request),
            "restore" => http.RestoreAccessPoint(request, key),
            "purge" => http.PurgeAccessPoint(request, key),
            _ => throw new ArgumentOutOfRangeException(nameof(function), function, null),
        };
    }

    private static void ShouldBeForbiddenWithoutDetails(AccessDeniedException exception)
    {
        exception.ErrorCode.ShouldBe(ErrorCodes.AccessDenied);
        var result = ErrorResponseMapping.ToActionResult(exception).ShouldBeOfType<ObjectResult>();
        result.StatusCode.ShouldBe(403);
        result.Value.ShouldBeOfType<ErrorResponse>().Details.ShouldBeNull();
    }

    // A deployment where every organization, project and view is deleted: the lifecycle routes do not ask it.
    private sealed class EverythingDeleted : IDeletionStateReader
    {
        public Task<DeletionState> GetStateAsync(string organization, string? project, bool allowCached, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(new DeletionState(RecordingDeletions.OrganizationNotice(organization), null, new Dictionary<string, DeletionNotice>()));
        }

        public Task<IReadOnlySet<string>> GetDeletedKeysAsync(IEnumerable<string> accessPointKeys, CancellationToken cancellationToken = default)
        {
            return Task.FromResult<IReadOnlySet<string>>(accessPointKeys.ToHashSet(StringComparer.Ordinal));
        }
    }
}
