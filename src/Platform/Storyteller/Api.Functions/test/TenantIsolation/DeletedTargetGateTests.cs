using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;

using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Annotating;
using _42.Platform.Storyteller.Api.Security;
using _42.Platform.Storyteller.Api.V1;

using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.WebJobs.Extensions.OpenApi.Core.Attributes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi.Models;

namespace _42.Platform.Storyteller.Api.Functions.UnitTests.TenantIsolation;

// The deleted-target gate (spec 424-390, section 14) over every HTTP function of the API, through the real middlewares and
// handlers of the tenant world (TenantPipeline): against a deleted organization, a deleted project and a deleted view of A,
// a user with the role (Owner of A) gets 404 OrganizationDeleted, ProjectDeleted or ViewDeleted with the deletion in
// Details, a machine of A a bare 401 (404 ViewDeleted without who deleted it for a view, D14), and no data service is
// reached. Every view a function names (its {view}, the {viewTo} of a diff, the view of a query) is set to the deleted view
// in turn. The functions the gate does not answer for are listed below with the reason. The role decides first: callers of
// A asking for a deleted B get the answers of the tenant isolation tests, and nothing reads B's stamps (D5).
[Collection(nameof(BearerValidationMode))]
public partial class DeletedTargetGateTests
{
    private const string DeletedView = "beta";
    private const string OtherView = TenantWorld.View;
    private const string OtherViewTo = "other";

    private const string PointLifecycle = "the lifecycle of an organization or a project calls nothing of the gate: the Owner of a deleted organization restores it (spec 424-390, 13 and 14)";
    private const string CallerLevel = "names no target: a list of the caller's own, which leaves deleted targets out in its service (GET v1/access/account through IDeletionStateReader.GetDeletedKeysAsync, DeletedTargetGateTests.Account_...; the exhibition through the reader, ExhibitionHttpTests)";
    private const string Anonymous = "anonymous: no caller and no target";
    private const string ServiceGated = "the service decides the role and then refuses a deleted target with TargetDeletedException (Phase 1); the handler answers its 404 (ServiceFunction_ThatRefusesADeletedTarget_AnswersItsNotFound)";
    private const string ServiceGatedMachine = "the service refuses a machine of a deleted target with 401 (Phase 1: CertificateRenewalOutcome.Refused, the federated token exchange)";
    private const string AccountRegistration = "an account registers once, and its creation refuses a deleted organization's name in the access service (Phase 1)";
    private const string ViewLifecycle = "the lifecycle of a view: a deleted view is what it is about; its project's check answers for a deleted organization or project";
    private const string ViewService = "the view service refuses a deleted view with 409 ViewDeleted (spec 424-390, 6; ViewsHttpTests.CreateAndUpdate_OfADeletedView_AreConflict)";

    private static readonly TenantTarget A = TenantIsolationHttpTests.A;

    private static readonly TenantTarget OrganizationA = new("organization A", TenantWorld.OrganizationA, TenantWorld.Project, TenantWorld.OrganizationA);

    // A's legacy dotted project (424-241) as its route names it, and through a dotted organization (acme.app/x): both name
    // its key acme.app.x, which A's user owns, and both are served from its access point.
    private static readonly TenantTarget Legacy = new("A's legacy dotted project", TenantWorld.OrganizationA, TenantWorld.LegacyProject, $"{TenantWorld.OrganizationA}.{TenantWorld.LegacyProject}");

    private static readonly TenantTarget LegacyThroughADottedOrganization = new(
        "A's legacy dotted project through a dotted organization",
        $"{TenantWorld.OrganizationA}.{TenantWorld.Project}",
        TenantWorld.LegacyProject[(TenantWorld.Project.Length + 1)..],
        Legacy.Key);

    // The functions the gate does not answer for at all, and why.
    private static readonly IReadOnlyDictionary<string, string> NotGated = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [nameof(DeletionHttp.GetAccessPointDeletionPreview)] = PointLifecycle,
        [nameof(DeletionHttp.DeleteAccessPoint)] = PointLifecycle,
        [nameof(DeletionHttp.GetAccessPointDeletion)] = PointLifecycle,
        [nameof(DeletionHttp.RestoreAccessPoint)] = PointLifecycle,
        [nameof(DeletionHttp.PurgeAccessPoint)] = PointLifecycle,
        [nameof(DeletionHttp.GetDeletions)] = CallerLevel,
        [nameof(AccessHttp.GetAccount)] = CallerLevel,
        [nameof(AccessHttp.GetAccessPoints)] = CallerLevel,
        [nameof(AccessHttp.GetProjects)] = CallerLevel,
        [nameof(InvitationsHttp.GetMyInvitations)] = CallerLevel,
        [nameof(InvitationsHttp.AcceptInvitation)] = CallerLevel,
        [nameof(InvitationsHttp.DeclineInvitation)] = CallerLevel,
        [nameof(ExhibitionHttp.GetExhibition)] = CallerLevel,
        [nameof(ExhibitionHttp.JoinExhibition)] = CallerLevel,
        [nameof(AccessHttp.GetCertificateAuthority)] = Anonymous,
        [nameof(AuthConfigurationHttp.GetAuthConfiguration)] = Anonymous,
        [nameof(TokenExchangeHttp.PostUserToken)] = Anonymous,
        [nameof(AuthorizationServerHttp.GetAuthorizationServerMetadata)] = Anonymous,
        [nameof(AuthorizationServerHttp.GetJsonWebKeySet)] = Anonymous,
        [nameof(MembersHttp.GetMembers)] = ServiceGated,
        [nameof(MembersHttp.SetMemberRole)] = ServiceGated,
        [nameof(MembersHttp.RemoveMember)] = ServiceGated,
        [nameof(InvitationsHttp.GetInvitations)] = ServiceGated,
        [nameof(InvitationsHttp.CreateInvitation)] = ServiceGated,
        [nameof(InvitationsHttp.ResendInvitation)] = ServiceGated,
        [nameof(InvitationsHttp.RevokeInvitation)] = ServiceGated,
        [nameof(AccessHttp.PostGrantPermission)] = ServiceGated,
        [nameof(AccessHttp.PostRevokePermission)] = ServiceGated,
        [nameof(AccessHttp.PostAccessPoints)] = ServiceGated,
        [nameof(AccessHttp.PostAccount)] = AccountRegistration,
        [nameof(CertificatesHttp.PostRenewCertificate)] = ServiceGatedMachine,
        [nameof(FederationHttp.PostMachineToken)] = ServiceGatedMachine,
    };

    // The functions that name a view and do not refuse a deleted one at the gate, and why.
    private static readonly IReadOnlyDictionary<string, string> ViewNotGated = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [nameof(ViewDeletionHttp.GetViewDeletionPreview)] = ViewLifecycle,
        [nameof(ViewDeletionHttp.DeleteView)] = ViewLifecycle,
        [nameof(ViewDeletionHttp.GetViewDeletion)] = ViewLifecycle,
        [nameof(ViewDeletionHttp.RestoreView)] = ViewLifecycle,
        [nameof(ViewDeletionHttp.PurgeView)] = ViewLifecycle,
        [nameof(ViewsHttp.CreateView)] = ViewService,
        [nameof(ViewsHttp.UpdateView)] = ViewService,
    };

    public static TheoryData<string, TenantCaller> GatedFunctions => Matrix(GatedRoutes());

    public static TheoryData<string, string, TenantCaller> ViewInputsOfFunctions
    {
        get
        {
            var data = new TheoryData<string, string, TenantCaller>();

            foreach (var route in GatedRoutes().Where(route => route.Address == TenantAddress.Route && !ViewNotGated.ContainsKey(route.Function)))
            {
                foreach (var input in ViewInputs(route.Function))
                {
                    foreach (var caller in TenantWorld.Callers)
                    {
                        data.Add(route.Function, input, caller);
                    }
                }
            }

            return data;
        }
    }

    public static TheoryData<string, TenantCaller> GatedFunctionsOfARoute =>
        Matrix(GatedRoutes().Where(route => route.Address == TenantAddress.Route));

    public static TheoryData<string, TenantCaller> FunctionsWithoutAView =>
        Matrix(GatedRoutes().Where(route => route.Address == TenantAddress.Route && ViewInputs(route.Function).Count == 0));

    public static TheoryData<string, TenantCaller> ServiceFunctions =>
        Matrix(TenantRoutes.All.Where(route => NotGated.GetValueOrDefault(route.Function) == ServiceGated), [TenantCaller.User, TenantCaller.DelegatedUser]);

    // The table classifies every HTTP function: the gate answers for it, or it is listed with its reason; the view's
    // exceptions are functions that name a view.
    [Fact]
    public void Inventory_EveryHttpFunction_IsGatedOrAnExceptionWithItsReason()
    {
        foreach (var (name, _) in TenantRoutes.Functions)
        {
            var route = TenantRoutes.Get(name);

            if (route.Gate != TenantGate.Api)
            {
                NotGated.ShouldContainKey(name, $"{name} ({route.Gate}) is not answered by the gate: list it with its reason");
            }
        }

        NotGated.Keys.ShouldBeSubsetOf(TenantRoutes.Functions.Keys);
        ViewNotGated.Keys.ShouldBeSubsetOf(TenantRoutes.Functions.Keys);

        // CreateView names its view in its body (ViewCreate.Name), the others in their route.
        ViewNotGated.Keys.Where(name => name != nameof(ViewsHttp.CreateView)).ShouldAllBe(name => ViewInputs(name).Count > 0);

        // The scope of the view's gate: every function that names a view, but its lifecycle and the view service's writes.
        GatedRoutes().Count(route => !ViewNotGated.ContainsKey(route.Function) && ViewInputs(route.Function).Count > 0).ShouldBe(89);
    }

    [Theory]
    [MemberData(nameof(GatedFunctions))]
    public async Task DeletedOrganization_IsNotFoundForUsersAndUnauthorizedForMachines(string function, TenantCaller caller)
    {
        var route = TenantRoutes.Get(function);
        var deletions = new DeletedTargets().Organization(TenantWorld.OrganizationA);

        var failures = await RunAsync(deletions, route, caller, route.Address == TenantAddress.Key ? [A, OrganizationA] : [A], ErrorCodes.OrganizationDeleted);

        failures.ShouldBeEmpty($"{caller} on {function} of a deleted organization");
        ShouldReadFreshForUsersOnly(deletions, caller);
    }

    [Theory]
    [MemberData(nameof(GatedFunctions))]
    public async Task DeletedProject_IsNotFoundForUsersAndUnauthorizedForMachines(string function, TenantCaller caller)
    {
        var route = TenantRoutes.Get(function);
        var deletions = new DeletedTargets().Project(TenantWorld.OrganizationA, TenantWorld.Project);

        var failures = await RunAsync(deletions, route, caller, [A], ErrorCodes.ProjectDeleted);

        // The organization of a deleted project is not deleted: its own routes are not refused by the gate.
        if (route.Address == TenantAddress.Key)
        {
            var world = await TenantWorld.GetAsync();
            var outcome = await InvokeAsync(world, deletions, route, caller, OrganizationA);

            if (outcome.Body?.Contains("Deleted\"", StringComparison.Ordinal) == true || outcome.Status == 401)
            {
                failures.Add($"{OrganizationA}: {outcome} (the organization of a deleted project is not deleted)");
            }
        }

        failures.ShouldBeEmpty($"{caller} on {function} of a deleted project");
        ShouldReadFreshForUsersOnly(deletions, caller);
    }

    // Each view the function names, set to the deleted view while the others name active views.
    [Theory]
    [MemberData(nameof(ViewInputsOfFunctions))]
    public async Task DeletedView_InEveryViewTheFunctionNames_IsNotFound(string function, string input, TenantCaller caller)
    {
        var route = TenantRoutes.Get(function);
        var deletions = new DeletedTargets().View(TenantWorld.OrganizationA, TenantWorld.Project, DeletedView);
        var world = await TenantWorld.GetAsync();
        var (routeValues, queryValues) = ViewValues(input);

        var outcome = await InvokeAsync(world, deletions, route, caller, A, routeValues, queryValues);

        GateProblem(route, caller, outcome, ErrorCodes.ViewDeleted).ShouldBeNull($"{caller} on {function} with the deleted view as {input}: {outcome}");
        ShouldReadFreshForUsersOnly(deletions, caller);
    }

    // A deleted legacy dotted project, or its deleted organization, through its own route and through a dotted organization
    // (acme.app/x): the role check matches the key acme.app.x, so the gate reads that project's stamps (app.x of acme), never
    // a missing organization acme.app; a machine of A, read in the project app, is refused by the project its route names.
    [Theory]
    [MemberData(nameof(GatedFunctionsOfARoute))]
    public async Task DeletedLegacyDottedProject_ThroughItsDottedRoutes_IsNotFoundForUsersAndUnauthorizedForMachines(string function, TenantCaller caller)
    {
        var route = TenantRoutes.Get(function);
        var failures = new List<string>();

        foreach (var (deletions, errorCode) in new[]
        {
            (new DeletedTargets().Project(TenantWorld.OrganizationA, TenantWorld.LegacyProject), ErrorCodes.ProjectDeleted),
            (new DeletedTargets().Organization(TenantWorld.OrganizationA), ErrorCodes.OrganizationDeleted),
        })
        {
            failures.AddRange((await RunAsync(deletions, route, caller, [Legacy, LegacyThroughADottedOrganization], errorCode)).Select(failure => $"{errorCode}: {failure}"));
            ShouldReadFreshForUsersOnly(deletions, caller);
        }

        failures.ShouldBeEmpty($"{caller} on {function} of a deleted legacy dotted project");
    }

    // A deleted view of a legacy dotted project, in every view the function names, through both of its routes.
    [Theory]
    [MemberData(nameof(ViewInputsOfFunctions))]
    public async Task DeletedViewOfALegacyDottedProject_ThroughItsDottedRoutes_IsNotFound(string function, string input, TenantCaller caller)
    {
        var route = TenantRoutes.Get(function);
        var deletions = new DeletedTargets().View(TenantWorld.OrganizationA, TenantWorld.LegacyProject, DeletedView);
        var world = await TenantWorld.GetAsync();
        var (routeValues, queryValues) = ViewValues(input);
        var failures = new List<string>();

        foreach (var target in new[] { Legacy, LegacyThroughADottedOrganization })
        {
            var outcome = await InvokeAsync(world, deletions, route, caller, target, routeValues, queryValues);

            if (GateProblem(route, caller, outcome, ErrorCodes.ViewDeleted) is { } problem)
            {
                failures.Add($"{target}: {outcome} ({problem})");
            }
        }

        failures.ShouldBeEmpty($"{caller} on {function} with the deleted view of a legacy dotted project as {input}");
        ShouldReadFreshForUsersOnly(deletions, caller);
    }

    // A deleted view refuses only what names it: the project's other routes answer as before (D14).
    [Theory]
    [MemberData(nameof(FunctionsWithoutAView))]
    public async Task DeletedView_FunctionThatNamesNoView_IsNotRefused(string function, TenantCaller caller)
    {
        var route = TenantRoutes.Get(function);
        var deletions = new DeletedTargets().View(TenantWorld.OrganizationA, TenantWorld.Project, DeletedView);
        var world = await TenantWorld.GetAsync();

        var outcome = await InvokeAsync(world, deletions, route, caller, A);

        ControlProblem(route, caller, outcome).ShouldBeNull($"{caller} on {function} of a project with a deleted view: {outcome}");
    }

    // The writes of the view service decide in the service (409 ViewDeleted): the gate lets them through to it.
    [Theory]
    [InlineData(nameof(ViewsHttp.CreateView))]
    [InlineData(nameof(ViewsHttp.UpdateView))]
    public async Task DeletedView_WritesOfTheViewService_ReachTheService(string function)
    {
        var route = TenantRoutes.Get(function);
        var deletions = new DeletedTargets().View(TenantWorld.OrganizationA, TenantWorld.Project, DeletedView);
        var world = await TenantWorld.GetAsync();

        var outcome = await InvokeAsync(world, deletions, route, TenantCaller.User, A, new Dictionary<string, string> { ["view"] = DeletedView });

        outcome.Reached.ShouldHaveSingleItem().Service.ShouldBe(nameof(IViewService), outcome.ToString());
    }

    // The role first: a caller of A asking for a deleted B is refused as if B were not deleted (403 for users, 401 for
    // machines), with nothing reached, and B's stamps are never read, so nobody outside B learns of its deletion.
    [Theory]
    [MemberData(nameof(GatedFunctions))]
    public async Task DeletedTargetOfAnotherOrganization_IsRefusedAsBefore_WithoutReadingItsStamps(string function, TenantCaller caller)
    {
        var route = TenantRoutes.Get(function);
        var deletions = new DeletedTargets()
            .Organization(TenantWorld.OrganizationB)
            .Project(TenantWorld.OrganizationB, TenantWorld.Project)
            .View(TenantWorld.OrganizationB, TenantWorld.Project, TenantWorld.View)
            .View(TenantWorld.OrganizationB, TenantWorld.Project, DeletedView);
        var world = await TenantWorld.GetAsync();
        var failures = new List<string>();

        foreach (var target in route.Address == TenantAddress.Route ? TenantIsolationHttpTests.RoutesOfB : TenantIsolationHttpTests.KeysOfB)
        {
            var outcome = await InvokeAsync(world, deletions, route, caller, target);
            var expected = route.UsersOnly && TenantWorld.IsMachine(caller) ? 403 : TenantWorld.IsMachine(caller) ? 401 : 403;

            if (outcome.Status != expected || outcome.Reached.Count > 0 || outcome.Body?.Contains("Deleted\"", StringComparison.Ordinal) == true)
            {
                failures.Add($"{target}: {outcome} (expected {expected}, nothing reached, nothing of the deletion)");
            }
        }

        failures.ShouldBeEmpty($"{caller} of A on {function} of a deleted B");
        deletions.Reads.ShouldBeEmpty();
    }

    // Members, invitations, grants and the creation of access points: the service refuses a deleted target after its role
    // decision, and the handler answers its 404 with the deletion, as the gate does.
    [Theory]
    [MemberData(nameof(ServiceFunctions))]
    public async Task ServiceFunction_ThatRefusesADeletedTarget_AnswersItsNotFound(string function, TenantCaller caller)
    {
        var route = TenantRoutes.Get(function);
        var world = await TenantWorld.GetAsync();
        var notice = DeletedTargets.Notice(DeletionTargetKind.Project, TenantWorld.OrganizationA, TenantWorld.Project);
        var services = new RefusingServices(world.Services, notice);

        var outcome = await InvokeAsync(world, new DeletedTargets(), route, caller, A, handlerServices: services);

        services.Refusals.ShouldBeGreaterThan(0, outcome.ToString());
        outcome.Status.ShouldBe(404, outcome.ToString());
        ErrorCodeOf(outcome).ShouldBe(ErrorCodes.ProjectDeleted, outcome.ToString());
    }

    // GET v1/access/account answers the map without deleted targets: a deleted project, and every key of a deleted
    // organization; the stamps of every key are asked for.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Account_LeavesDeletedTargetsOutOfTheAccessMap(bool organization)
    {
        var route = TenantRoutes.Get(nameof(AccessHttp.GetAccount));
        var world = await TenantWorld.GetAsync();
        var deletions = organization
            ? new DeletedTargets().Organization(TenantWorld.OrganizationA)
            : new DeletedTargets().Project(TenantWorld.OrganizationA, TenantWorld.Project);

        var outcome = await InvokeAsync(world, deletions, route, TenantCaller.User, A);

        var account = outcome.Answer.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<Account>();
        account.Id.ShouldBe(TenantWorld.UserA);
        account.AccessMap.ShouldBe(
            organization
                ? new Dictionary<string, AccountRole>()
                : new Dictionary<string, AccountRole> { [TenantWorld.OrganizationA] = AccountRole.Owner, [Legacy.Key] = AccountRole.Owner },
            ignoreOrder: true);
        deletions.KeyReads.ShouldBe([TenantWorld.OrganizationA, A.Key, Legacy.Key], ignoreOrder: true);
    }

    [Fact]
    public async Task Account_WithoutDeletedTargets_IsTheStoredOne()
    {
        var route = TenantRoutes.Get(nameof(AccessHttp.GetAccount));
        var world = await TenantWorld.GetAsync();
        var deletions = new DeletedTargets().Organization(TenantWorld.OrganizationB);

        var outcome = await InvokeAsync(world, deletions, route, TenantCaller.User, A);

        outcome.Answer.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<Account>().AccessMap.ShouldBe(
            new Dictionary<string, AccountRole> { [TenantWorld.OrganizationA] = AccountRole.Owner, [A.Key] = AccountRole.Owner, [Legacy.Key] = AccountRole.Owner },
            ignoreOrder: true);
    }

    // The routes the gate answers for: every function the API checks itself, but the lifecycle of an access point.
    private static IReadOnlyList<TenantRoute> GatedRoutes()
    {
        return [.. TenantRoutes.All.Where(route => route.Gate == TenantGate.Api && !NotGated.ContainsKey(route.Function))];
    }

    // The views a function names: "route:view" and "route:viewTo" of its route, and "query:view" of a documented query
    // parameter. No request body of the API names a view: the annotations' viewName is replaced by the route's view.
    private static IReadOnlyList<string> ViewInputs(string function)
    {
        var method = TenantRoutes.Functions[function];
        var inputs = RouteParameter().Matches(TenantRoutes.Trigger(method)!.Route!)
            .Select(match => match.Groups["name"].Value)
            .Where(name => name is Definitions.Parameters.View or Definitions.Parameters.ViewTo)
            .Select(name => $"route:{name}")
            .ToList();

        if (method.GetCustomAttributes<OpenApiParameterAttribute>().Any(parameter => parameter.Name == Definitions.Parameters.View && parameter.In == ParameterLocation.Query))
        {
            inputs.Add($"query:{Definitions.Parameters.View}");
        }

        return inputs;
    }

    // The deleted view as the given input, and active views as the others.
    private static (Dictionary<string, string> Route, Dictionary<string, string> Query) ViewValues(string input)
    {
        var route = new Dictionary<string, string>
        {
            [Definitions.Parameters.View] = OtherView,
            [Definitions.Parameters.ViewTo] = OtherViewTo,
        };
        var query = new Dictionary<string, string>();

        switch (input)
        {
            case "route:view":
                route[Definitions.Parameters.View] = DeletedView;
                break;
            case "route:viewTo":
                route[Definitions.Parameters.ViewTo] = DeletedView;
                break;
            case "query:view":
                query[Definitions.Parameters.View] = DeletedView;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(input), input, null);
        }

        return (route, query);
    }

    private static async Task<List<string>> RunAsync(DeletedTargets deletions, TenantRoute route, TenantCaller caller, IReadOnlyList<TenantTarget> targets, string errorCode)
    {
        var world = await TenantWorld.GetAsync();
        var failures = new List<string>();

        foreach (var target in targets)
        {
            var outcome = await InvokeAsync(world, deletions, route, caller, target);

            if (GateProblem(route, caller, outcome, errorCode) is { } problem)
            {
                failures.Add($"{target}: {outcome} ({problem})");
            }
        }

        return failures;
    }

    // One request with the deletions of the test, its tokens validated as in Release.
    private static async Task<TenantOutcome> InvokeAsync(
        TenantWorld world,
        DeletedTargets deletions,
        TenantRoute route,
        TenantCaller caller,
        TenantTarget target,
        IReadOnlyDictionary<string, string>? routeValues = null,
        IReadOnlyDictionary<string, string>? queryValues = null,
        IServiceProvider? handlerServices = null)
    {
        var previous = BearerValidationMode.DecodeWithoutValidation;
        BearerValidationMode.DecodeWithoutValidation = false;
        DeletedTargets.Current = deletions;

        try
        {
            return await TenantPipeline.InvokeAsync(world, route, caller, target, routeValues, queryValues, handlerServices);
        }
        finally
        {
            DeletedTargets.Current = null;
            BearerValidationMode.DecodeWithoutValidation = previous;
        }
    }

    // What the gate answers: a machine on a route for users only and the delegated user on a route no actor may call are
    // refused before it, as always (403); a machine of a deleted organization or project gets a bare 401; users, and
    // machines on a deleted view, 404 with the code and the deletion in Details (without who deleted it for a machine).
    // Nothing past the gate is reached.
    private static string? GateProblem(TenantRoute route, TenantCaller caller, TenantOutcome outcome, string errorCode)
    {
        if (outcome.Reached.Count > 0)
        {
            return "a service was reached";
        }

        if (route.UsersOnly && TenantWorld.IsMachine(caller))
        {
            return outcome.Status == 403 ? null : "a machine is refused on a route for users only (403)";
        }

        if (route.ActorsRefused && caller == TenantCaller.DelegatedUser)
        {
            return outcome.Status == 403 && ErrorCodeOf(outcome) == ErrorCodes.ActorRestricted ? null : "every actor is refused (403 ActorRestricted)";
        }

        if (TenantWorld.IsMachine(caller) && errorCode != ErrorCodes.ViewDeleted)
        {
            return outcome.Status == 401 && string.IsNullOrEmpty(outcome.Body) ? null : "a machine of a deleted target gets a bare 401";
        }

        if (outcome.Status != 404 || ErrorCodeOf(outcome) != errorCode)
        {
            return $"404 {errorCode}";
        }

        using var body = JsonDocument.Parse(outcome.Body!);
        var details = body.RootElement.GetProperty("Details");
        var deletedBy = details.TryGetProperty("DeletedBy", out var actor) && actor.ValueKind != JsonValueKind.Null;

        if (details.GetProperty("Organization").GetString() != TenantWorld.OrganizationA || details.GetProperty("DeletionId").GetString() is not { Length: > 0 })
        {
            return "the deletion in Details";
        }

        return deletedBy == !TenantWorld.IsMachine(caller) ? null : "who deleted it goes to users only";
    }

    // As TenantIsolationHttpTests' control: past the gate (a service reached, or the function's own answer).
    private static string? ControlProblem(TenantRoute route, TenantCaller caller, TenantOutcome outcome)
    {
        if (route.UsersOnly && TenantWorld.IsMachine(caller))
        {
            return outcome.Status == 403 && outcome.Reached.Count == 0 ? null : "a machine is refused on a route for users only";
        }

        if (route.ActorsRefused && caller == TenantCaller.DelegatedUser)
        {
            return outcome.Status == 403 && outcome.Reached.Count == 0 ? null : "every actor is refused";
        }

        return !outcome.IsRefused && (outcome.Reached.Count > 0 || outcome.Status == route.ControlStatus) ? null : "the request gets past the gate";
    }

    private static string? ErrorCodeOf(TenantOutcome outcome)
    {
        if (string.IsNullOrEmpty(outcome.Body))
        {
            return null;
        }

        using var body = JsonDocument.Parse(outcome.Body);
        return body.RootElement.TryGetProperty("ErrorCode", out var code) ? code.GetString() : null;
    }

    // Users read the stamps fresh, machines may take a copy of up to a minute.
    private static void ShouldReadFreshForUsersOnly(DeletedTargets deletions, TenantCaller caller)
    {
        deletions.Reads.ShouldAllBe(read => read.AllowCached == TenantWorld.IsMachine(caller));
    }

    private static TheoryData<string, TenantCaller> Matrix(IEnumerable<TenantRoute> routes, IReadOnlyList<TenantCaller>? callers = null)
    {
        var data = new TheoryData<string, TenantCaller>();

        foreach (var route in routes)
        {
            foreach (var caller in callers ?? TenantWorld.Callers)
            {
                data.Add(route.Function, caller);
            }
        }

        return data;
    }

    [GeneratedRegex(@"\{(?<name>\w+)(:[^}]*)?\}")]
    private static partial Regex RouteParameter();

    // The services of a handler whose services refuse a deleted target: the access service answers the members of the
    // gate as the tenants' does and throws TargetDeletedException for any other, as does every other service.
    private sealed class RefusingServices(IServiceProvider world, DeletionNotice notice) : IServiceProvider, IServiceProviderIsService
    {
        private readonly TripwireServiceProvider _tripwires = new(world);
        private int _refusals;

        public int Refusals => _refusals;

        public object? GetService(Type serviceType)
        {
            if (serviceType == typeof(IServiceProvider) || serviceType == typeof(IServiceProviderIsService))
            {
                return this;
            }

            if (serviceType == typeof(IAccessService))
            {
                return RefusingProxy.Create(serviceType, world.GetRequiredService<IAccessService>(), this);
            }

            var service = _tripwires.GetService(serviceType);
            return service is TripwireProxy ? RefusingProxy.Create(serviceType, gate: null, this) : service;
        }

        public bool IsService(Type serviceType) => _tripwires.IsService(serviceType);

        public Exception Refuse()
        {
            Interlocked.Increment(ref _refusals);
            return new TargetDeletedException(notice);
        }
    }

    // A service that refuses a deleted target; an access service still answers the members of the gate.
    private class RefusingProxy : DispatchProxy
    {
        private static readonly string[] GateMembers = [nameof(IAccessService.GetAccountRoleAsync), nameof(IAccessService.GetMachineAccessAsync), nameof(IAccessService.GetAccountAsync)];

        private object? _gate;
        private RefusingServices? _services;

        public static object Create(Type serviceType, object? gate, RefusingServices services)
        {
            var proxy = DispatchProxy.Create(serviceType, typeof(RefusingProxy));
            ((RefusingProxy)proxy)._gate = gate;
            ((RefusingProxy)proxy)._services = services;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (_gate is not null && GateMembers.Contains(targetMethod!.Name))
            {
                return targetMethod.Invoke(_gate, args);
            }

            var refusal = _services!.Refuse();
            var returnType = targetMethod!.ReturnType;

            // The refusal of an async member ends in its task, as the service's own would.
            if (returnType == typeof(Task))
            {
                return Task.FromException(refusal);
            }

            if (returnType.IsGenericType && returnType.GetGenericTypeDefinition() == typeof(Task<>))
            {
                return typeof(Task).GetMethod(nameof(Task.FromException), 1, [typeof(Exception)])!
                    .MakeGenericMethod(returnType.GetGenericArguments()[0])
                    .Invoke(null, [refusal]);
            }

            throw refusal;
        }
    }
}
