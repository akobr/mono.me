using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Api.ErrorHandling;
using _42.Platform.Storyteller.Api.Models;
using _42.Platform.Storyteller.Api.Security;
using _42.Platform.Storyteller.Api.V1;
using _42.Platform.Storyteller.Deleting;

using Microsoft.AspNetCore.Mvc;

namespace _42.Platform.Storyteller.Api.Functions.UnitTests;

// The lifecycle routes of a view (spec 424-390, 13 and 16). The changes (delete, restore, purge) are for the person alone,
// checked in this order: a user (machines 403), no actor (403 ActorRestricted), the Administrator role of the project
// (403), the view default (409), the typed name (400 ConfirmationRequired) and a recent sign-in (401 StepUpRequired). The
// reads are for Administrators, through an actor too. The role checks run as in a Release build in either build
// (UserRoleChecks.Enforce); machines, actors, the confirmation and the step-up are checked in every build.
public class ViewDeletionHttpTests
{
    private const string Organization = "acme";
    private const string Project = "web";
    private const string ProjectKey = "acme.web";
    private const string View = "beta";
    private const string ManagingViewsNeedsUser = "Managing views needs a user with the Administrator role.";

    private static readonly string[] Changes = ["delete", "restore", "purge"];

    private static readonly string[] Everything = ["preview", "delete", "deletion", "restore", "purge"];

    private static bool DevAuth => HttpRequestDataExtensions.IsDevelopmentAuthentication;

    // The Administrators and the Owners of the project manage its views.
    [Theory]
    [InlineData(AccountRole.Administrator)]
    [InlineData(AccountRole.Owner)]
    public async Task EveryRoute_ByAnAdministratorOfTheProject_ReachesTheService(AccountRole role)
    {
        using var roleChecks = UserRoleChecks.Enforce();

        foreach (var function in Everything)
        {
            var (http, deletions, _) = Create(new() { [ProjectKey] = role });

            var result = await CallAsync(http, function, Request(function), View);

            deletions.Calls.ShouldHaveSingleItem(function).ShouldStartWith(ExpectedCall(function), Case.Sensitive);

            switch (function)
            {
                case "delete" or "purge":
                    result.ShouldBeOfType<AcceptedResult>().Value.ShouldBeOfType<ViewDeletion>().View.ShouldBe(View);
                    deletions.LastCaller!.Actor.Id.ShouldBe(TestRequests.UserId);
                    break;
                case "restore":
                    result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<View>().Name.ShouldBe(View);
                    break;
                case "preview":
                    result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<DeletionPreview>().Kind.ShouldBe(DeletionTargetKind.View);
                    break;
                default:
                    result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<ViewDeletion>().View.ShouldBe(View);
                    break;
            }
        }
    }

    // A view follows its project's role, as every route of the project's data: the roles below Administrator are refused,
    // and so is the Owner of the organization who is no member of the project.
    [Theory]
    [InlineData(AccountRole.ContributorWithSecrets)]
    [InlineData(AccountRole.Contributor)]
    [InlineData(AccountRole.Reader)]
    [InlineData(AccountRole.None)]
    public async Task EveryRoute_RefusesTheRolesBelowAdministrator(AccountRole role)
    {
        using var roleChecks = UserRoleChecks.Enforce();

        foreach (var function in Everything)
        {
            var (http, deletions, _) = Create(new() { [ProjectKey] = role, [Organization] = AccountRole.Owner });

            var exception = await Should.ThrowAsync<AccessDeniedException>(() => CallAsync(http, function, Request(function), View));

            exception.Message.ShouldBe($"No Administrator access to '{ProjectKey}'.", function);
            ShouldBeForbiddenWithoutDetails(exception);
            deletions.Calls.ShouldBeEmpty(function);
        }
    }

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
            var (http, deletions, reads) = Create(new() { [ProjectKey] = AccountRole.Owner });
            var machine = TestRequests.Machine(method: MethodOf(function), credentialKind: kind, mtls: kind is MachineCredentialKind.Certificate or MachineCredentialKind.CertificateAndApiKey);
            machine.Query[Definitions.Parameters.Confirm] = View;
            var carriesEverything = UserOnlyRoutes.Machine(MethodOf(function));
            carriesEverything.Query[Definitions.Parameters.Confirm] = View;

            await UserOnlyRoutes.ShouldRefuseMachineAsync(() => CallAsync(http, function, machine, View), ManagingViewsNeedsUser);
            await UserOnlyRoutes.ShouldRefuseMachineAsync(() => CallAsync(http, function, carriesEverything, View), ManagingViewsNeedsUser);
            deletions.Calls.ShouldBeEmpty(function);
            reads.AccountReads.ShouldBe(0, function);
        }
    }

    [Theory]
    [InlineData]
    [InlineData(ActorRestrictions.NoSecretReveal)]
    [InlineData(ActorRestrictions.ReadOnly)]
    [InlineData(ActorRestrictions.ReadOnly, ActorRestrictions.NoSecretReveal)]
    public async Task Changes_ThroughAnyActor_AreActorRestricted(params string[] restrictions)
    {
        foreach (var change in Changes)
        {
            var (http, deletions, reads) = Create(new() { [ProjectKey] = AccountRole.Owner });
            var request = Confirmed(TestRequests.DelegatedUser(restrictions, MethodOf(change)), View);

            var exception = await Should.ThrowAsync<AccessDeniedException>(() => CallAsync(http, change, request, View));

            exception.ErrorCode.ShouldBe(ErrorCodes.ActorRestricted, change);
            exception.Message.ShouldBe(ActorRefusedOperations.Message, change);
            deletions.Calls.ShouldBeEmpty(change);
            reads.AccountReads.ShouldBe(0, change);
        }
    }

    [Fact]
    public async Task Reads_ThroughAnActor_ReachTheService()
    {
        using var roleChecks = UserRoleChecks.Enforce();
        var (http, deletions, _) = Create(new() { [ProjectKey] = AccountRole.Administrator });
        string[] restrictions = [ActorRestrictions.ReadOnly, ActorRestrictions.NoSecretReveal];

        (await http.GetViewDeletionPreview(TestRequests.DelegatedUser(restrictions), Organization, Project, View)).ShouldBeOfType<OkObjectResult>();
        (await http.GetViewDeletion(TestRequests.DelegatedUser(restrictions), Organization, Project, View)).ShouldBeOfType<OkObjectResult>();

        deletions.Calls.ShouldBe([ExpectedCall("preview"), ExpectedCall("deletion") + "latest"]);
    }

    [Fact]
    public async Task Changes_WithAStaleSignIn_RequireAStepUp_AfterTheConfirmation()
    {
        foreach (var change in Changes)
        {
            var (http, deletions, _) = Create(new() { [ProjectKey] = AccountRole.Owner });

            await UserOnlyRoutes.ShouldRequireStepUpAsync(() => CallAsync(http, change, Request(change).WithSignIn(TestRequests.StaleSignIn), View));
            (await Should.ThrowAsync<InvalidInputException>(() => CallAsync(http, change, TestRequests.User(MethodOf(change)).WithSignIn(TestRequests.StaleSignIn), View)))
                .ErrorCode.ShouldBe(ErrorCodes.ConfirmationRequired, change);
            deletions.Calls.ShouldBeEmpty(change);
        }
    }

    // The typed name must be the view's name as routed, exactly.
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("BETA")]
    [InlineData("betax")]
    [InlineData(ProjectKey)]
    public async Task Changes_WithoutTheTypedName_AreConfirmationRequired(string? confirm)
    {
        foreach (var change in Changes)
        {
            var (http, deletions, _) = Create(new() { [ProjectKey] = AccountRole.Owner });
            var request = TestRequests.User(MethodOf(change));

            if (confirm is not null)
            {
                request.Query[Definitions.Parameters.Confirm] = confirm;
            }

            var exception = await Should.ThrowAsync<InvalidInputException>(() => CallAsync(http, change, request, View));

            exception.ErrorCode.ShouldBe(ErrorCodes.ConfirmationRequired, change);
            ErrorResponseMapping.ToActionResult(exception).ShouldBeOfType<ObjectResult>().StatusCode.ShouldBe(400);
            deletions.Calls.ShouldBeEmpty(change);
        }
    }

    // The view default always exists: its preview and its changes are refused after the role, before the confirmation and
    // the step-up.
    [Fact]
    public async Task TheDefaultView_IsDefaultViewProtected()
    {
        using var roleChecks = UserRoleChecks.Enforce();

        foreach (var function in new[] { "preview", "delete", "restore", "purge" })
        {
            var (http, deletions, _) = Create(new() { [ProjectKey] = AccountRole.Owner });

            var exception = await Should.ThrowAsync<ConflictException>(() => CallAsync(http, function, TestRequests.User(MethodOf(function)).WithSignIn(TestRequests.StaleSignIn), "default"));

            exception.ErrorCode.ShouldBe(ErrorCodes.DefaultViewProtected, function);
            ErrorResponseMapping.ToActionResult(exception).ShouldBeOfType<ObjectResult>().StatusCode.ShouldBe(409);
            deletions.Calls.ShouldBeEmpty(function);

            var (refusing, _, _) = Create(new() { [ProjectKey] = AccountRole.Reader });
            await Should.ThrowAsync<AccessDeniedException>(() => CallAsync(refusing, function, TestRequests.User(MethodOf(function)), "default"));
        }
    }

    [Fact]
    public async Task Checks_RunInTheirOrder()
    {
        using var roleChecks = UserRoleChecks.Enforce();
        var reader = new Dictionary<string, AccountRole> { [ProjectKey] = AccountRole.Reader };
        var owner = new Dictionary<string, AccountRole> { [ProjectKey] = AccountRole.Owner };

        await UserOnlyRoutes.ShouldRefuseMachineAsync(() => Create(reader).Http.DeleteView(UserOnlyRoutes.Machine("DELETE"), Organization, Project, "default"), ManagingViewsNeedsUser);

        (await Should.ThrowAsync<AccessDeniedException>(() => Create(reader).Http.DeleteView(TestRequests.DelegatedUser([], "DELETE").WithSignIn(TestRequests.StaleSignIn), Organization, Project, "default")))
            .ErrorCode.ShouldBe(ErrorCodes.ActorRestricted);

        (await Should.ThrowAsync<AccessDeniedException>(() => Create(reader).Http.DeleteView(TestRequests.User("DELETE").WithSignIn(TestRequests.StaleSignIn), Organization, Project, "default")))
            .ErrorCode.ShouldBe(ErrorCodes.AccessDenied);

        (await Should.ThrowAsync<ConflictException>(() => Create(owner).Http.DeleteView(TestRequests.User("DELETE").WithSignIn(TestRequests.StaleSignIn), Organization, Project, "default")))
            .ErrorCode.ShouldBe(ErrorCodes.DefaultViewProtected);

        (await Should.ThrowAsync<InvalidInputException>(() => Create(owner).Http.DeleteView(TestRequests.User("DELETE").WithSignIn(TestRequests.StaleSignIn), Organization, Project, View)))
            .ErrorCode.ShouldBe(ErrorCodes.ConfirmationRequired);

        await UserOnlyRoutes.ShouldRequireStepUpAsync(() => Create(owner).Http.DeleteView(Request("delete").WithSignIn(TestRequests.StaleSignIn), Organization, Project, View));

        var (http, deletions, _) = Create(owner);
        (await http.DeleteView(Request("delete"), Organization, Project, View)).ShouldBeOfType<AcceptedResult>();
        deletions.Calls.ShouldHaveSingleItem();
    }

    // Ancestor first: a view of a deleted project answers 404 ProjectDeleted with the project's deletion to its
    // Administrators; someone who is no member gets 403 without Details first.
    [Fact]
    public async Task AViewOfADeletedProject_AnswersProjectDeleted_OnlyToItsAdministrators()
    {
        using var roleChecks = UserRoleChecks.Enforce();

        foreach (var function in Everything)
        {
            var (http, deletions, _) = Create(new() { [ProjectKey] = AccountRole.Administrator });
            deletions.Failure = new TargetDeletedException(RecordingDeletions.ProjectNotice(Organization, Project));

            var exception = await Should.ThrowAsync<TargetDeletedException>(() => CallAsync(http, function, Request(function), View));

            var result = ErrorResponseMapping.ToActionResult(exception).ShouldBeOfType<ObjectResult>();
            result.StatusCode.ShouldBe(404, function);
            var error = result.Value.ShouldBeOfType<ErrorResponse>();
            error.ErrorCode.ShouldBe(ErrorCodes.ProjectDeleted, function);
            error.Details.ShouldBeOfType<DeletedTargetDetails>().Project.ShouldBe(Project);

            var (stranger, untouched, _) = Create(new());
            untouched.Failure = exception;
            ShouldBeForbiddenWithoutDetails(await Should.ThrowAsync<AccessDeniedException>(() => CallAsync(stranger, function, Request(function), View)));
            untouched.Calls.ShouldBeEmpty(function);
        }
    }

    [Theory]
    [InlineData(null, "latest")]
    [InlineData(" 0193a6f2c1d47a3b9e8f001122334455 ", RecordingDeletions.DeletionId)]
    public async Task GetViewDeletion_HandsTheViewAndTheIdToTheService(string? id, string expected)
    {
        var (http, deletions, _) = Create(new() { [ProjectKey] = AccountRole.Administrator });
        var request = TestRequests.User();

        if (id is not null)
        {
            request.Query[Definitions.Parameters.Id] = id;
        }

        (await http.GetViewDeletion(request, Organization, Project, View)).ShouldBeOfType<OkObjectResult>();

        deletions.Calls.ShouldBe([$"deletion-view:{ProjectKey}.{View}:{expected}"]);
    }

    [Fact]
    public async Task GetViewDeletion_WithoutADeletion_IsNotFound()
    {
        var (http, deletions, _) = Create(new() { [ProjectKey] = AccountRole.Administrator });
        deletions.HasNoDeletion = true;

        var exception = await Should.ThrowAsync<NotFoundException>(() => http.GetViewDeletion(TestRequests.User(), Organization, Project, View));

        exception.ErrorCode.ShouldBe(ErrorCodes.NotFound);
        ErrorResponseMapping.ToActionResult(exception).ShouldBeOfType<ObjectResult>().StatusCode.ShouldBe(404);
    }

    [Fact]
    public async Task InDebugBuilds_TheRoleIsSkipped_NothingElse()
    {
        if (!DevAuth)
        {
            return;
        }

        var (http, deletions, _) = Create(new());

        await http.DeleteView(Request("delete"), Organization, Project, View);
        (await Should.ThrowAsync<AccessDeniedException>(() => http.DeleteView(Confirmed(TestRequests.DelegatedUser([], "DELETE"), View), Organization, Project, View))).ErrorCode.ShouldBe(ErrorCodes.ActorRestricted);
        (await Should.ThrowAsync<ConflictException>(() => http.DeleteView(Request("delete"), Organization, Project, "default"))).ErrorCode.ShouldBe(ErrorCodes.DefaultViewProtected);
        await UserOnlyRoutes.ShouldRequireStepUpAsync(() => http.DeleteView(Request("delete").WithSignIn(TestRequests.StaleSignIn), Organization, Project, View));

        deletions.Calls.ShouldBe([$"delete-view:{ProjectKey}.{View}:{TestRequests.UserId}"]);
    }

    private static (ViewDeletionHttp Http, RecordingDeletions Deletions, MapAccess Reads) Create(Dictionary<string, AccountRole> map)
    {
        var deletions = new RecordingDeletions();
        var (access, reads) = MapAccess.Create(map);
        return (new ViewDeletionHttp(deletions, access), deletions, reads);
    }

    private static string ExpectedCall(string function)
    {
        return function switch
        {
            "preview" => $"preview-view:{ProjectKey}.{View}",
            "deletion" => $"deletion-view:{ProjectKey}.{View}:",
            _ => $"{function}-view:{ProjectKey}.{View}:{TestRequests.UserId}",
        };
    }

    // A user's request of the function with a fresh sign-in, confirmed with the view's name for a change.
    private static TestHttpRequestData Request(string function)
    {
        var request = TestRequests.User(MethodOf(function));
        return Changes.Contains(function) ? Confirmed(request, View) : request;
    }

    private static TestHttpRequestData Confirmed(TestHttpRequestData request, string confirm)
    {
        request.Query[Definitions.Parameters.Confirm] = confirm;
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

    private static Task<IActionResult> CallAsync(ViewDeletionHttp http, string function, TestHttpRequestData request, string view)
    {
        return function switch
        {
            "preview" => http.GetViewDeletionPreview(request, Organization, Project, view),
            "delete" => http.DeleteView(request, Organization, Project, view),
            "deletion" => http.GetViewDeletion(request, Organization, Project, view),
            "restore" => http.RestoreView(request, Organization, Project, view),
            "purge" => http.PurgeView(request, Organization, Project, view),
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
}
