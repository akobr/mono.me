using System.Net;
using System.Security.Claims;
using System.Text.Json;

using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Accessing.Model;
using _42.Platform.Storyteller.Api.ErrorHandling;
using _42.Platform.Storyteller.Api.Security;
using _42.Platform.Storyteller.Api.V1;
using _42.Platform.Storyteller.Features;
using _42.Platform.Storyteller.KeyValues.Policy;

using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.IdentityModel.Tokens;

namespace _42.Platform.Storyteller.Api.Functions.UnitTests;

public class MachineHttpTests
{
    private const string KeycloakId = "42.sform.org1.proj1.0123456789abcdef0123456789abcdef";

    private const string NoRuntimeScope = "A machine needs at least one runtime scope: AnnotationRead, AnnotationWrite, ConfigurationRead, ConfigurationWrite, SecretsRead or SecretsWrite.";

    // The scopes of a new machine and the role they need (spec 4), each with every role of a user.
    public static TheoryData<MachineScope[], AccountRole, AccountRole> RequestedScopes => WithEveryRole(
        ([MachineScope.AnnotationRead], AccountRole.Contributor),
        ([MachineScope.AnnotationWrite, MachineScope.ConfigurationWrite], AccountRole.Contributor),
        ([MachineScope.ConfigurationRead, MachineScope.SecretsRead], AccountRole.ContributorWithSecrets),
        ([MachineScope.SecretsWrite], AccountRole.ContributorWithSecrets),
        ([MachineScope.ConfigurationRead, MachineScope.ConfigurationTransfer], AccountRole.Administrator),
        ([MachineScope.ConfigurationWrite, MachineScope.SchemaWrite], AccountRole.Administrator),
        ([MachineScope.ConfigurationWrite, MachineScope.TemplateWrite], AccountRole.Administrator),
        ([MachineScope.AnnotationWrite, MachineScope.AnnotationManage], AccountRole.Administrator),
        ([MachineScope.ConfigurationWrite, MachineScope.SecretsWrite, MachineScope.KeyValueManage], AccountRole.Administrator));

    // The scopes of a stored machine and the role its reset and its delete need, each with every role of a user.
    public static TheoryData<MachineScope[], AccountRole, AccountRole> StoredScopes => WithEveryRole(
        ([MachineScope.AnnotationRead, MachineScope.ConfigurationRead], AccountRole.Contributor),
        ([MachineScope.AnnotationRead, MachineScope.AnnotationWrite, MachineScope.ConfigurationRead, MachineScope.ConfigurationWrite], AccountRole.Contributor),
        ([MachineScope.ConfigurationRead, MachineScope.SecretsRead], AccountRole.ContributorWithSecrets),
        ([MachineScope.SecretsRead, MachineScope.SecretsWrite], AccountRole.ContributorWithSecrets),
        ([MachineScope.AnnotationRead, MachineScope.ConfigurationRead, MachineScope.ConfigurationTransfer], AccountRole.Administrator),
        ([MachineScope.ConfigurationRead, MachineScope.ConfigurationWrite, MachineScope.SecretsRead, MachineScope.KeyValueManage], AccountRole.Administrator),
        ([.. MachineScopes.All], AccountRole.Administrator));

    // Scopes whose credentials read secrets (SecretsWrite brings SecretsRead).
    public static TheoryData<MachineScope[]> SecretReadingScopes => new()
    {
        { [MachineScope.ConfigurationRead, MachineScope.SecretsRead] },
        { [MachineScope.SecretsWrite] },
    };

    private static bool DevAuth => HttpRequestDataExtensions.IsDevelopmentAuthentication;

    // The role checks of users look up one role per check; Debug builds (DEV_AUTH) skip them.
    [Fact]
    public async Task GetMachine_StoredRecord_ReturnsIt()
    {
        var stored = Machine();
        var access = new RecordingAccess(stored);
        var http = CreateHttp(access);

        var result = await http.GetMachine(ContributorRequest(), "org1", "proj1", KeycloakId);

        var ok = result.ShouldBeOfType<OkObjectResult>();
        ok.Value.ShouldBeSameAs(stored);
        access.Calls.ShouldBe([$"get:org1/proj1/{KeycloakId}"]);
        access.Roles.ShouldBe(RoleLookups("org1.proj1"));
    }

    // The reset and the delete read the stored machine once each for their role rule; its runtime scopes need no more
    // than the Contributor of the route, so no second role is looked up.
    [Fact]
    public async Task KeycloakId_GetResetAndDelete_ReachTheAccessService()
    {
        var access = new RecordingAccess(Machine());
        var http = CreateHttp(access);

        (await http.GetMachine(ContributorRequest(), "org1", "proj1", KeycloakId)).ShouldBeOfType<OkObjectResult>();
        var reset = await http.PutMachine(ContributorRequest(), "org1", "proj1", KeycloakId);
        (await http.DeleteMachine(ContributorRequest(), "org1", "proj1", KeycloakId)).ShouldBeOfType<OkResult>();

        reset.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<MachineAccess>().AccessKey.ShouldBe("new-secret");
        access.Calls.ShouldBe(
            [
                $"get:org1/proj1/{KeycloakId}",
                $"get:org1/proj1/{KeycloakId}",
                $"reset:org1/proj1/{KeycloakId}",
                $"get:org1/proj1/{KeycloakId}",
                $"delete:org1/proj1/{KeycloakId}",
            ]);
        access.Roles.ShouldBe(RoleLookups("org1.proj1", "org1.proj1", "org1.proj1"));
    }

    // The machines' partition also holds certificate records, shared certificates and access audit records. Their ids
    // are no machine ids, so the routes of one machine refuse them before any read, reset or delete (424-115).
    [Theory]
    [MemberData(nameof(AccessPartitionDocumentIds.All), MemberType = typeof(AccessPartitionDocumentIds))]
    public async Task IdOfAnotherDocumentOfThePartition_GetResetAndDelete_AreBadRequestWithoutAnyCall(string id)
    {
        var access = new RecordingAccess(Machine());
        var http = CreateHttp(access);

        IActionResult[] results =
        [
            await http.GetMachine(ContributorRequest(), "org1", "proj1", id),
            await http.PutMachine(ContributorRequest(), "org1", "proj1", id),
            await http.DeleteMachine(ContributorRequest(), "org1", "proj1", id),
        ];

        foreach (var result in results)
        {
            result.ShouldBeOfType<BadRequestObjectResult>().Value.ShouldBeOfType<Models.ErrorResponse>().Message.ShouldBe(Definitions.Errors.InvalidMachineId);
        }

        access.Calls.ShouldBeEmpty();
        access.Callers.ShouldBeEmpty();
    }

    // The access audit records who created, reset and deleted a machine, and the request it came with.
    [Fact]
    public async Task CreateResetAndDelete_PassTheAccessCaller()
    {
        var access = new RecordingAccess(Machine());
        var http = CreateHttp(access);

        await http.PostMachines(ContributorRequest(FunctionTestDoubles.ToJsonBody(MachineCreate(null))), "org1", "proj1");
        await http.PutMachine(ContributorRequest(), "org1", "proj1", KeycloakId);
        await http.DeleteMachine(ContributorRequest(), "org1", "proj1", KeycloakId);

        access.Calls.Where(call => !call.StartsWith("get:", StringComparison.Ordinal))
            .ShouldBe(["create:org1/proj1", $"reset:org1/proj1/{KeycloakId}", $"delete:org1/proj1/{KeycloakId}"]);
        access.Callers.Count.ShouldBe(3);

        foreach (var caller in access.Callers)
        {
            caller.ShouldBeUserCaller();
        }
    }

    // Through an actor, the reset is recorded as the account via the actor.
    [Fact]
    public async Task PutMachine_ThroughAnActor_PassesTheAccessCallerViaTheActor()
    {
        var access = new RecordingAccess(Machine()) { Role = AccountRole.ContributorWithSecrets };
        var http = CreateHttp(access);

        (await http.PutMachine(RestrictedActorRequest("PUT"), "org1", "proj1", KeycloakId)).ShouldBeOfType<OkObjectResult>();

        access.Callers.ShouldHaveSingleItem().ShouldBeUserCaller(via: TestRequests.ActorId);
    }

    [Fact]
    public async Task GetMachineAuthentication_WithoutAStoredPolicy_ReturnsTheDeploymentDefaults()
    {
        var http = CreateHttp(new RecordingAccess(Machine()), new PolicyStore());

        var result = await http.GetMachineAuthentication(ContributorRequest(), "Org1.Proj1");

        var policy = result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<MachineAuthenticationPolicy>();
        policy.EnabledCredentialKinds.ShouldBe([MachineCredentialKind.Certificate]);
        policy.CredentialKind.ShouldBe(MachineCredentialKind.Certificate);
        policy.CertificateLifetimeDays.ShouldBe(180);
    }

    [Fact]
    public async Task GetMachineAuthentication_LegacyPolicy_IsReturnedWithItsOneKindEnabled()
    {
        var store = new PolicyStore { Stored = new MachineAuthenticationPolicy { CredentialKind = MachineCredentialKind.ApiKey, CertificateLifetimeDays = 30 } };
        var http = CreateHttp(new RecordingAccess(Machine()), store);

        var result = await http.GetMachineAuthentication(ContributorRequest(), "org1.proj1");

        var policy = result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<MachineAuthenticationPolicy>();
        policy.EnabledCredentialKinds.ShouldBe([MachineCredentialKind.ApiKey]);
        policy.CertificateLifetimeDays.ShouldBe(30);
        store.Reads.ShouldBe(["org1.proj1"]);
    }

    // The settings show the kinds next to which machines get secrets, which is read past the cache: an instance's old copy
    // would say that no machine gets them.
    [Fact]
    public async Task GetMachineAuthentication_ReadsTheStoredPolicyPastTheCache()
    {
        var store = new PolicyStore
        {
            Cached = new MachineAuthenticationPolicy { CredentialKind = MachineCredentialKind.ApiKey },
            Stored = new MachineAuthenticationPolicy { EnabledCredentialKinds = [MachineCredentialKind.ApiKey, MachineCredentialKind.Federated] },
        };
        var http = CreateHttp(new RecordingAccess(Machine()), store);

        var result = await http.GetMachineAuthentication(ContributorRequest(), "org1.proj1");

        result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<MachineAuthenticationPolicy>()
            .EnabledCredentialKinds.ShouldBe([MachineCredentialKind.ApiKey, MachineCredentialKind.Federated]);
    }

    // Setting the policy is for Administrators.
    [Fact]
    public async Task PutMachineAuthentication_StoresTheNormalizedPolicyAndReturnsTheEffectiveOne()
    {
        var store = new PolicyStore();
        var http = CreateHttp(Administrator(), store);
        var requested = new MachineAuthenticationPolicy
        {
            EnabledCredentialKinds = [MachineCredentialKind.ClientCredentials, MachineCredentialKind.ApiKey],
        };

        var result = await http.PutMachineAuthentication(ContributorRequest(FunctionTestDoubles.ToJsonBody(requested)), "org1.proj1");

        store.Stored.ShouldNotBeNull();
        store.Stored.EnabledCredentialKinds.ShouldBe([MachineCredentialKind.ApiKey, MachineCredentialKind.ClientCredentials]);
        store.Stored.CredentialKind.ShouldBe(MachineCredentialKind.ClientCredentials);
        store.Stored.CertificateLifetimeDays.ShouldBeNull();
        var policy = result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<MachineAuthenticationPolicy>();
        policy.CertificateLifetimeDays.ShouldBe(180);
    }

    // The deployment turned a kind off (424-458): another error than a mistake in the policy, since the policy is well formed.
    [Fact]
    public async Task PutMachineAuthentication_AKindTheDeploymentTurnedOff_IsNotOffered()
    {
        var store = new PolicyStore { Stored = new MachineAuthenticationPolicy { EnabledCredentialKinds = [MachineCredentialKind.ApiKey] } };
        var http = CreateHttp(Administrator(), store, turnedOff: [MachineCredentialKind.ClientCredentials]);
        var body = FunctionTestDoubles.ToJsonBody(new MachineAuthenticationPolicy { EnabledCredentialKinds = [MachineCredentialKind.ApiKey, MachineCredentialKind.ClientCredentials] });

        var exception = await Should.ThrowAsync<ConflictException>(() => http.PutMachineAuthentication(ContributorRequest(body), "org1.proj1"));

        exception.ErrorCode.ShouldBe(ErrorCodes.FeatureNotOffered);
        store.Caller.ShouldBeNull("nothing was stored");
    }

    [Fact]
    public async Task PutMachineAuthentication_AKindOutsideThePlan_IsNotInPlan()
    {
        var store = new PolicyStore { Stored = new MachineAuthenticationPolicy { EnabledCredentialKinds = [MachineCredentialKind.ApiKey] } };
        var plans = new FixedPlans().Without(PlatformFeatures.FederatedMachines);
        var body = FunctionTestDoubles.ToJsonBody(new MachineAuthenticationPolicy { EnabledCredentialKinds = [MachineCredentialKind.ApiKey, MachineCredentialKind.Federated] });

        var exception = await Should.ThrowAsync<ConflictException>(() => CreateHttp(Administrator(), store, plans: plans).PutMachineAuthentication(ContributorRequest(body), "org1.proj1"));

        exception.ErrorCode.ShouldBe(ErrorCodes.FeatureNotInPlan);
        plans.AskedForNew.ShouldBe([("org1", PlatformFeatures.FederatedMachines)], "only for what is enabled now");
        store.Caller.ShouldBeNull("nothing was stored");
    }

    // What the project enabled before the plan lost it stays enabled, so an unrelated save must go through.
    [Fact]
    public async Task PutMachineAuthentication_AnUnrelatedSave_WorksWithAKindOutsideThePlan()
    {
        var stored = new MachineAuthenticationPolicy
        {
            EnabledCredentialKinds = [MachineCredentialKind.ApiKey, MachineCredentialKind.Federated],
            CredentialKind = MachineCredentialKind.ApiKey,
        };
        var store = new PolicyStore { Stored = stored };
        var plans = new FixedPlans().Without(PlatformFeatures.FederatedMachines);

        await CreateHttp(Administrator(), store, plans: plans)
            .PutMachineAuthentication(ContributorRequest(FunctionTestDoubles.ToJsonBody(stored with { CertificateLifetimeDays = 30 })), "org1.proj1");

        store.Stored!.CertificateLifetimeDays.ShouldBe(30);
        store.Stored.EnabledCredentialKinds.ShouldBe(stored.EnabledCredentialKinds);
        plans.AskedForNew.ShouldBeEmpty();
    }

    // The save needed no plan because the project had the kind. When somebody turns it off meanwhile, the save must not bring
    // it back past the plan.
    [Fact]
    public async Task PutMachineAuthentication_AKindOutsideThePlan_ThatIsTurnedOffMeanwhile_IsConflict()
    {
        var stored = new MachineAuthenticationPolicy
        {
            EnabledCredentialKinds = [MachineCredentialKind.ApiKey, MachineCredentialKind.Federated],
            CredentialKind = MachineCredentialKind.ApiKey,
        };
        var without = stored with { EnabledCredentialKinds = [MachineCredentialKind.ApiKey] };
        var store = new PolicyStore { Stored = stored };
        store.BeforeSet = () => store.Stored = without;
        var http = CreateHttp(Administrator(), store, plans: new FixedPlans().Without(PlatformFeatures.FederatedMachines));
        var body = FunctionTestDoubles.ToJsonBody(stored with { CertificateLifetimeDays = 30 });

        await Should.ThrowAsync<ConflictException>(() => http.PutMachineAuthentication(ContributorRequest(body), "org1.proj1"));

        store.Stored.ShouldBeSameAs(without);
        store.Caller.ShouldBeNull("nothing was stored");
    }

    // Two reasons at once: the one that no plan changes is told.
    [Fact]
    public async Task PutMachineAuthentication_AKindNeitherOfferedNorInThePlan_IsNotOffered()
    {
        var plans = new FixedPlans().Without(PlatformFeatures.Certificates);
        var http = CreateHttp(Administrator(), new PolicyStore(), turnedOff: [MachineCredentialKind.Certificate, MachineCredentialKind.CertificateAndApiKey], plans: plans);
        var body = FunctionTestDoubles.ToJsonBody(new MachineAuthenticationPolicy { EnabledCredentialKinds = [MachineCredentialKind.Certificate] });

        (await Should.ThrowAsync<ConflictException>(() => http.PutMachineAuthentication(ContributorRequest(body), "org1.proj1"))).ErrorCode.ShouldBe(ErrorCodes.FeatureNotOffered);
        plans.AskedForNew.ShouldBeEmpty();
    }

    // The clients see a turned-off kind only as such, so a save of anything else must not take it from the project: it would
    // be missing once the deployment offers it again.
    [Fact]
    public async Task PutMachineAuthentication_KeepsTheKindsOfTheProjectThatAreTurnedOff()
    {
        var stored = new MachineAuthenticationPolicy
        {
            EnabledCredentialKinds = [MachineCredentialKind.ApiKey, MachineCredentialKind.ClientCredentials],
            CredentialKind = MachineCredentialKind.ApiKey,
        };
        var store = new PolicyStore { Stored = stored };
        var http = CreateHttp(Administrator(), store, turnedOff: [MachineCredentialKind.ClientCredentials]);

        var read = (await http.GetMachineAuthentication(ContributorRequest(), "org1.proj1")).ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<MachineAuthenticationPolicy>();
        read.EnabledCredentialKinds.ShouldBe([MachineCredentialKind.ApiKey]);
        read.TurnedOffCredentialKinds.ShouldBe([MachineCredentialKind.ClientCredentials]);

        var body = FunctionTestDoubles.ToJsonBody(read with { CertificateLifetimeDays = 30 });
        var saved = (await http.PutMachineAuthentication(ContributorRequest(body), "org1.proj1")).ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<MachineAuthenticationPolicy>();

        saved.EnabledCredentialKinds.ShouldBe([MachineCredentialKind.ApiKey]);
        saved.TurnedOffCredentialKinds.ShouldBe([MachineCredentialKind.ClientCredentials]);
        store.Stored!.EnabledCredentialKinds.ShouldBe([MachineCredentialKind.ApiKey, MachineCredentialKind.ClientCredentials]);
        store.Stored.CertificateLifetimeDays.ShouldBe(30);
        store.Stored.TurnedOffCredentialKinds.ShouldBeNull("that is only an answer");
        store.Expected.ShouldNotBeNull().Policy.ShouldBe(stored, "what is kept must still be stored at the write");
        store.Expected!.SecretDeliveryKinds.ShouldBeNull("nothing was decided by the machines that get secrets");
    }

    // The deployment offers the kind again between the read and the save: the client sends back what it read.
    [Fact]
    public async Task PutMachineAuthentication_KeepsAKindThatIsOfferedAgainSinceTheRead()
    {
        var store = new PolicyStore
        {
            Stored = new MachineAuthenticationPolicy
            {
                EnabledCredentialKinds = [MachineCredentialKind.ApiKey, MachineCredentialKind.ClientCredentials],
                CredentialKind = MachineCredentialKind.ApiKey,
            },
        };
        var availability = new SwitchableAvailability();
        availability.TurnOff(MachineCredentialKind.ClientCredentials);
        var http = new AccessHttp(Administrator(), FunctionTestDoubles.ApiJsonOptions, NullLogger<AccessHttp>.Instance, policyStore: store, availability: availability);
        var read = (await http.GetMachineAuthentication(ContributorRequest(), "org1.proj1")).ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<MachineAuthenticationPolicy>();

        availability.TurnEverythingOn();
        var body = FunctionTestDoubles.ToJsonBody(read with { CertificateLifetimeDays = 30 });
        var saved = (await http.PutMachineAuthentication(ContributorRequest(body), "org1.proj1")).ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<MachineAuthenticationPolicy>();

        saved.EnabledCredentialKinds.ShouldBe([MachineCredentialKind.ApiKey, MachineCredentialKind.ClientCredentials]);
        store.Stored!.EnabledCredentialKinds.ShouldBe([MachineCredentialKind.ApiKey, MachineCredentialKind.ClientCredentials]);
        store.Stored.CertificateLifetimeDays.ShouldBe(30);
    }

    // In the first seconds of an instance the platform may not have said yet what is off. The body doesn't name the kind
    // then, because no client sees it, so only the stored policy tells to wait for it.
    [Fact]
    public async Task PutMachineAuthentication_KeepsAStoredKindWhoseSwitchArrivesNow()
    {
        var store = new PolicyStore
        {
            Stored = new MachineAuthenticationPolicy
            {
                EnabledCredentialKinds = [MachineCredentialKind.ApiKey, MachineCredentialKind.ClientCredentials],
                CredentialKind = MachineCredentialKind.ApiKey,
            },
        };
        var availability = new SwitchableAvailability();
        availability.TurnOffOnceAskedFor(MachineCredentialKind.ClientCredentials);
        var http = new AccessHttp(Administrator(), FunctionTestDoubles.ApiJsonOptions, NullLogger<AccessHttp>.Instance, policyStore: store, availability: availability);
        var body = FunctionTestDoubles.ToJsonBody(new MachineAuthenticationPolicy { EnabledCredentialKinds = [MachineCredentialKind.ApiKey] });

        var saved = (await http.PutMachineAuthentication(ContributorRequest(body), "org1.proj1")).ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<MachineAuthenticationPolicy>();

        saved.TurnedOffCredentialKinds.ShouldBe([MachineCredentialKind.ClientCredentials]);
        store.Stored!.EnabledCredentialKinds.ShouldBe([MachineCredentialKind.ApiKey, MachineCredentialKind.ClientCredentials]);
    }

    // The policy store records the change with the caller: the account via the actor that acted for it.
    [Fact]
    public async Task PutMachineAuthentication_ThroughAnActor_PassesTheAccessCallerViaTheActor()
    {
        var store = new PolicyStore();
        var http = CreateHttp(Administrator(), store);
        var policy = FunctionTestDoubles.ToJsonBody(new MachineAuthenticationPolicy { CredentialKind = MachineCredentialKind.ApiKey });

        (await http.PutMachineAuthentication(TestRequests.DelegatedUser(method: "PUT", body: policy), "org1.proj1")).ShouldBeOfType<OkObjectResult>();

        store.Caller.ShouldBeUserCaller(via: TestRequests.ActorId);
    }

    // An actor under NoSecretReveal (an AI assistant) may not enable a credential kind whose machines then get the secrets,
    // in every build: refused only when the project chose that kind (or none) and has such a machine with a Secrets scope
    // (424-480).
    [Theory]
    [InlineData(new SecretDeliveryKind[0], MachineCredentialKind.ApiKey, MachineScope.SecretsRead, true)]
    [InlineData(new SecretDeliveryKind[0], MachineCredentialKind.ApiKey, MachineScope.SecretsWrite, true)]
    [InlineData(new[] { SecretDeliveryKind.Federated }, MachineCredentialKind.Federated, MachineScope.SecretsRead, true)]
    [InlineData(new[] { SecretDeliveryKind.Federated }, MachineCredentialKind.ApiKey, MachineScope.SecretsRead, false)]
    [InlineData(new SecretDeliveryKind[0], MachineCredentialKind.ApiKey, MachineScope.ConfigurationRead, false)]
    public async Task PutMachineAuthentication_ThatLetsMachinesInThatGetSecrets_ThroughARestrictedActor_IsActorRestricted(
        SecretDeliveryKind[] chosen,
        MachineCredentialKind enabled,
        MachineScope scope,
        bool isRefused)
    {
        var access = new RecordingAccess(Machine() with { CredentialKind = enabled, Scopes = [MachineScope.AnnotationRead, scope] }) { Role = AccountRole.Administrator };
        var store = new PolicyStore { Stored = new MachineAuthenticationPolicy { CredentialKind = MachineCredentialKind.ClientCredentials } };
        var http = CreateHttp(access, store, FixedKeyValuePolicies.For(chosen));
        var body = FunctionTestDoubles.ToJsonBody(new MachineAuthenticationPolicy { EnabledCredentialKinds = [MachineCredentialKind.ClientCredentials, enabled] });

        if (!isRefused)
        {
            (await http.PutMachineAuthentication(RestrictedActorRequest("PUT", body), "org1.proj1")).ShouldBeOfType<OkObjectResult>();
            return;
        }

        var exception = await Should.ThrowAsync<AccessDeniedException>(() => http.PutMachineAuthentication(RestrictedActorRequest("PUT", body), "org1.proj1"));

        exception.ErrorCode.ShouldBe(ErrorCodes.ActorRestricted);
        exception.Message.ShouldContain("more machines");
        store.Caller.ShouldBeNull("nothing was stored");

        (await http.PutMachineAuthentication(TestRequests.DelegatedUser([], "PUT", body), "org1.proj1")).ShouldBeOfType<OkObjectResult>("an actor that may reveal secrets");
    }

    // A person enables what they want, and through a restricted actor a kind that is enabled already, or fewer kinds, pass.
    [Fact]
    public async Task PutMachineAuthentication_ThatLetsNoMoreMachinesIn_ThroughARestrictedActor_IsStored()
    {
        var access = new RecordingAccess(Machine() with { CredentialKind = MachineCredentialKind.ApiKey, Scopes = [MachineScope.SecretsRead] }) { Role = AccountRole.Administrator };
        var store = new PolicyStore { Stored = new MachineAuthenticationPolicy { EnabledCredentialKinds = [MachineCredentialKind.ApiKey, MachineCredentialKind.ClientCredentials] } };
        var http = CreateHttp(access, store, FixedKeyValuePolicies.For());
        var fewer = FunctionTestDoubles.ToJsonBody(new MachineAuthenticationPolicy { CredentialKind = MachineCredentialKind.ApiKey });
        var more = FunctionTestDoubles.ToJsonBody(new MachineAuthenticationPolicy { EnabledCredentialKinds = [MachineCredentialKind.ApiKey, MachineCredentialKind.Federated] });

        (await http.PutMachineAuthentication(RestrictedActorRequest("PUT", fewer), "org1.proj1")).ShouldBeOfType<OkObjectResult>();
        store.Stored!.EnabledCredentialKinds.ShouldBe([MachineCredentialKind.ApiKey]);
        store.Expected.ShouldNotBeNull().Policy.EnabledCredentialKinds.ShouldBe([MachineCredentialKind.ApiKey, MachineCredentialKind.ClientCredentials], "the policy that was compared");

        (await http.PutMachineAuthentication(ContributorRequest(more), "org1.proj1")).ShouldBeOfType<OkObjectResult>();
        store.Stored!.EnabledCredentialKinds.ShouldBe([MachineCredentialKind.ApiKey, MachineCredentialKind.Federated]);
        store.Expected.ShouldBeNull("the last write of a person wins");
    }

    // Without a stored policy the write is bound to that: an empty policy, not null, which would bind it to nothing.
    [Fact]
    public async Task PutMachineAuthentication_WithoutAStoredPolicy_ThroughARestrictedActor_IsBoundToNone()
    {
        var store = new PolicyStore();
        var http = CreateHttp(Administrator(), store, FixedKeyValuePolicies.For());
        var body = FunctionTestDoubles.ToJsonBody(new MachineAuthenticationPolicy { CredentialKind = MachineCredentialKind.Certificate });

        (await http.PutMachineAuthentication(RestrictedActorRequest("PUT", body), "org1.proj1")).ShouldBeOfType<OkObjectResult>();

        store.Expected.ShouldNotBeNull().Policy.ShouldBe(new MachineAuthenticationPolicy());
    }

    // A person turns Federated off between the check and the write of an assistant that sends the kinds it read: they must
    // not come back through the assistant.
    [Fact]
    public async Task PutMachineAuthentication_ChangedAfterTheCheck_ThroughARestrictedActor_IsConflict()
    {
        var access = new RecordingAccess(Machine() with { CredentialKind = MachineCredentialKind.Federated, Scopes = [MachineScope.SecretsRead] }) { Role = AccountRole.Administrator };
        var both = new MachineAuthenticationPolicy { EnabledCredentialKinds = [MachineCredentialKind.ApiKey, MachineCredentialKind.Federated], CredentialKind = MachineCredentialKind.ApiKey };
        var onlyApiKey = new MachineAuthenticationPolicy { EnabledCredentialKinds = [MachineCredentialKind.ApiKey], CredentialKind = MachineCredentialKind.ApiKey };
        var store = new PolicyStore { Stored = both };
        store.BeforeSet = () => store.Stored = onlyApiKey;
        var http = CreateHttp(access, store, FixedKeyValuePolicies.For());
        var body = FunctionTestDoubles.ToJsonBody(both with { CertificateLifetimeDays = 90 });

        var exception = await Should.ThrowAsync<ConflictException>(() => http.PutMachineAuthentication(RestrictedActorRequest("PUT", body), "org1.proj1"));

        exception.ErrorCode.ShouldBe(ErrorCodes.Conflict);
        store.Stored.ShouldBe(onlyApiKey);
    }

    // The check also rests on the machines that get secrets, so the write is bound to these too, not only to the policy.
    [Fact]
    public async Task PutMachineAuthentication_ThroughARestrictedActor_IsBoundToTheMachinesThatGetSecrets()
    {
        var access = new RecordingAccess(Machine() with { CredentialKind = MachineCredentialKind.ApiKey, Scopes = [MachineScope.SecretsRead] }) { Role = AccountRole.Administrator };
        var store = new PolicyStore { Stored = new MachineAuthenticationPolicy { EnabledCredentialKinds = [MachineCredentialKind.Federated] } };
        var http = CreateHttp(access, store, FixedKeyValuePolicies.For(SecretDeliveryKind.Federated));
        var body = FunctionTestDoubles.ToJsonBody(new MachineAuthenticationPolicy { EnabledCredentialKinds = [MachineCredentialKind.Federated, MachineCredentialKind.ApiKey] });

        (await http.PutMachineAuthentication(RestrictedActorRequest("PUT", body), "org1.proj1")).ShouldBeOfType<OkObjectResult>("machines with an API key get no secrets");

        store.Expected.ShouldNotBeNull().SecretDeliveryKinds.ShouldBe([SecretDeliveryKind.Federated]);
    }

    // "Certificate, CertificateAndApiKey" would be 1 | 2, ClientCredentials: a kind nobody asked for. A kind is one name.
    [Theory]
    [InlineData("""{ "EnabledCredentialKinds": ["Certificate, CertificateAndApiKey"] }""", "$.EnabledCredentialKinds[0]")]
    [InlineData("""{ "EnabledCredentialKinds": ["ApiKey"], "CredentialKind": "ApiKey,ApiKey" }""", "$.CredentialKind")]
    public async Task PutMachineAuthentication_KindNamesJoinedByCommas_AreBadRequestAndNotStored(string body, string path)
    {
        var store = new PolicyStore();
        var http = CreateHttp(Administrator(), store);

        var result = await http.PutMachineAuthentication(ContributorRequest(body), "org1.proj1");

        result.ShouldBeOfType<BadRequestObjectResult>().Value.ShouldBeOfType<Models.ErrorResponse>()
            .Message.ShouldBe($"The request body is not a machine authentication policy (at {path}).");
        store.Stored.ShouldBeNull();
    }

    [Fact]
    public async Task PutMachineAuthentication_KindsAsNamesOrIntegers_AreRead()
    {
        var store = new PolicyStore();
        var http = CreateHttp(Administrator(), store);

        (await http.PutMachineAuthentication(ContributorRequest("""{ "EnabledCredentialKinds": ["federated", 0], "CredentialKind": "Federated" }"""), "org1.proj1")).ShouldBeOfType<OkObjectResult>();

        store.Stored!.EnabledCredentialKinds.ShouldBe([MachineCredentialKind.ApiKey, MachineCredentialKind.Federated], ignoreOrder: true);
        store.Stored.CredentialKind.ShouldBe(MachineCredentialKind.Federated);
    }

    [Fact]
    public async Task PutMachineAuthentication_InvalidPolicy_IsBadRequestAndNotStored()
    {
        var store = new PolicyStore();
        var http = CreateHttp(Administrator(), store);
        var requested = new MachineAuthenticationPolicy
        {
            EnabledCredentialKinds = [MachineCredentialKind.Certificate],
            CredentialKind = MachineCredentialKind.ApiKey,
        };

        var result = await http.PutMachineAuthentication(ContributorRequest(FunctionTestDoubles.ToJsonBody(requested)), "org1.proj1");

        result.ShouldBeOfType<BadRequestObjectResult>().Value.ShouldBeOfType<Models.ErrorResponse>()
            .Message.ShouldBe("The default credential kind ApiKey is not one of the enabled kinds.");
        store.Stored.ShouldBeNull();
    }

    // A user role check, so Debug builds (DEV_AUTH) skip it.
    [Fact]
    public async Task PutMachineAuthentication_ByAContributor_IsAccessDeniedAndNotStored()
    {
        if (DevAuth)
        {
            return;
        }

        var store = new PolicyStore();
        var http = CreateHttp(new RecordingAccess(Machine()), store);
        var policy = new MachineAuthenticationPolicy { CredentialKind = MachineCredentialKind.ApiKey };

        var exception = await Should.ThrowAsync<AccessDeniedException>(
            () => http.PutMachineAuthentication(ContributorRequest(FunctionTestDoubles.ToJsonBody(policy)), "org1.proj1"));

        exception.Message.ShouldBe("No Administrator access to 'org1.proj1'.");
        store.Stored.ShouldBeNull();
    }

    [Fact]
    public async Task MachineAuthentication_OfAnOrganization_IsBadRequest()
    {
        var http = CreateHttp(Administrator(), new PolicyStore());
        var policy = new MachineAuthenticationPolicy { CredentialKind = MachineCredentialKind.ApiKey };

        (await http.GetMachineAuthentication(ContributorRequest(), "org1")).ShouldBeOfType<BadRequestObjectResult>();
        (await http.PutMachineAuthentication(ContributorRequest(FunctionTestDoubles.ToJsonBody(policy)), "org1")).ShouldBeOfType<BadRequestObjectResult>();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task PostMachines_BlankAnnotationKey_CreatesAMachineOfTheWholeProject(string? annotationKey)
    {
        var access = new RecordingAccess(Machine());
        var http = CreateHttp(access);

        var result = await http.PostMachines(ContributorRequest(FunctionTestDoubles.ToJsonBody(MachineCreate(annotationKey))), "org1", "proj1");

        result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<MachineAccess>().AnnotationKey.ShouldBeNull();
        access.Created.ShouldNotBeNull();
        access.Created.AnnotationKey.ShouldBeNull();
        access.Created.Organization.ShouldBe("org1");
        access.Created.Project.ShouldBe("proj1");
    }

    [Theory]
    [InlineData("EXE..northwind.invoicing.prod", "exe.northwind.invoicing.prod")]
    [InlineData("Rst.Billing", "rst.Billing")]
    [InlineData("uxe.Northwind.Invoicing.Prod..Worker", "uxe.Northwind.Invoicing.Prod.Worker")]
    public async Task PostMachines_AnnotationKey_IsPassedInItsCanonicalForm(string annotationKey, string expected)
    {
        var access = new RecordingAccess(Machine());
        var http = CreateHttp(access);

        var result = await http.PostMachines(ContributorRequest(FunctionTestDoubles.ToJsonBody(MachineCreate(annotationKey))), "org1", "proj1");

        result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<MachineAccess>().AnnotationKey.ShouldBe(expected);
        access.Created.ShouldNotBeNull();
        access.Created.AnnotationKey.ShouldBe(expected);
        access.Created.Scopes.ShouldBe([MachineScope.ConfigurationRead]);
    }

    [Theory]
    [InlineData("rst.Billing")]
    [InlineData("sbt.Northwind")]
    [InlineData("unt.Billing.Invoices")]
    [InlineData("usg.Northwind.Billing")]
    [InlineData("cnt.Northwind.Prod")]
    [InlineData("exe.northwind.invoicing.prod")]
    [InlineData("uxe.Northwind.Invoicing.Prod.Worker")]
    public async Task PostMachines_CanonicalAnnotationKey_IsPassedUnchanged(string annotationKey)
    {
        var access = new RecordingAccess(Machine());
        var http = CreateHttp(access);

        var result = await http.PostMachines(ContributorRequest(FunctionTestDoubles.ToJsonBody(MachineCreate(annotationKey))), "org1", "proj1");

        result.ShouldBeOfType<OkObjectResult>();
        access.Created.ShouldNotBeNull();
        access.Created.AnnotationKey.ShouldBe(annotationKey);
    }

    // A wrong segment count ('sbt.a.b') or an unknown type code is refused before the service is asked.
    [Theory]
    [InlineData("my-annotation-key")]
    [InlineData("sbt.a.b")]
    [InlineData("xyz.a")]
    public async Task PostMachines_InvalidAnnotationKey_IsBadRequestAndNoMachineIsCreated(string annotationKey)
    {
        var access = new RecordingAccess(Machine());
        var http = CreateHttp(access);

        var result = await http.PostMachines(ContributorRequest(FunctionTestDoubles.ToJsonBody(MachineCreate(annotationKey))), "org1", "proj1");

        var error = result.ShouldBeOfType<BadRequestObjectResult>().Value.ShouldBeOfType<Models.ErrorResponse>();
        error.ErrorCode.ShouldBe(ErrorCodes.InvalidKey);
        error.Message.ShouldContain(annotationKey);
        access.Created.ShouldBeNull();
    }

    // The worker's [FromBody] binding failed these bodies with a 500 before the handler ran. The API reads enum names:
    // the scope strings and the kebab case that only sform accepts, and the names of the removed presets, are no
    // machine scopes, so such a body is not a machine either.
    [Theory]
    [InlineData("", "The machine is missing.")]
    [InlineData("null", "The machine is missing.")]
    [InlineData("[1, 2]", "The request body is not a machine (at $).")]
    [InlineData("""{ "Organization": "", "Project": "", "Scopes": ["Bogus"] }""", "The request body is not a machine (at $.Scopes[0]).")]
    [InlineData("""{ "Organization": "", "Project": "", "Scopes": ["Annotation.Read"] }""", "The request body is not a machine (at $.Scopes[0]).")]
    [InlineData("""{ "Organization": "", "Project": "", "Scopes": ["Configuration.Transfer"] }""", "The request body is not a machine (at $.Scopes[0]).")]
    [InlineData("""{ "Organization": "", "Project": "", "Scopes": ["annotation-read"] }""", "The request body is not a machine (at $.Scopes[0]).")]
    [InlineData("""{ "Organization": "", "Project": "", "Scopes": ["DefaultRead"] }""", "The request body is not a machine (at $.Scopes[0]).")]
    [InlineData("""{ "Organization": "", "Project": "", "Scopes": ["ConfigurationRead", "SecretsReadWrite"] }""", "The request body is not a machine (at $.Scopes[1]).")]
    [InlineData("""{ "Organization": "", "Project": "", "Scopes": "AnnotationRead" }""", "The request body is not a machine (at $.Scopes).")]
    public async Task PostMachines_MissingOrInvalidBody_IsBadRequestAndNoMachineIsCreated(string body, string message)
    {
        var access = new RecordingAccess(Machine());
        var http = CreateHttp(access);

        var result = await http.PostMachines(ContributorRequest(body), "org1", "proj1");

        var error = result.ShouldBeOfType<BadRequestObjectResult>().Value.ShouldBeOfType<Models.ErrorResponse>();
        error.Message.ShouldBe(message);
        error.ErrorCode.ShouldBeNull();
        access.Created.ShouldBeNull();
    }

    // JsonStringEnumConverter ORs names joined by commas, although MachineScope is no [Flags] enum: "AnnotationWrite,
    // ConfigurationRead" would be ConfigurationWrite and "ConfigurationRead, SecretsRead" ConfigurationTransfer. A scope
    // is one name, so such a value is not a machine scope, an escaped comma and a trailing one too. An Owner may give
    // every scope, so only the body refuses them.
    [Theory]
    [InlineData("""["AnnotationWrite, ConfigurationRead"]""", "$.Scopes[0]")]
    [InlineData("""["AnnotationWrite,ConfigurationRead"]""", "$.Scopes[0]")]
    [InlineData("""["AnnotationRead", "ConfigurationRead, SecretsRead"]""", "$.Scopes[1]")]
    [InlineData("""["AnnotationRead", "SecretsRead", "ConfigurationWrite,TemplateWrite"]""", "$.Scopes[2]")]
    [InlineData("""["AnnotationRead,"]""", "$.Scopes[0]")]
    public async Task PostMachines_ScopeNamesJoinedByCommas_AreBadRequestAndNoMachineIsCreated(string list, string path)
    {
        var access = new RecordingAccess(Machine()) { Role = AccountRole.Owner };
        var http = CreateHttp(access);
        var body = $$"""{ "Organization": "", "Project": "", "Scopes": {{list}} }""";

        var result = await http.PostMachines(ContributorRequest(body), "org1", "proj1");

        var error = result.ShouldBeOfType<BadRequestObjectResult>().Value.ShouldBeOfType<Models.ErrorResponse>();
        error.Message.ShouldBe($"The request body is not a machine (at {path}).");
        error.ErrorCode.ShouldBeNull();
        access.Created.ShouldBeNull();
    }

    [Fact]
    public async Task PostMachines_PropertyAndEnumNamesInAnyCase_AreRead()
    {
        var access = new RecordingAccess(Machine());
        var http = CreateHttp(access);
        const string body = """{ "organization": "", "project": "", "scopes": ["configurationread"] }""";

        var result = await http.PostMachines(ContributorRequest(body), "org1", "proj1");

        result.ShouldBeOfType<OkObjectResult>();
        access.Created.ShouldNotBeNull();
        access.Created.Scopes.ShouldBe([MachineScope.ConfigurationRead]);
    }

    // The stored form, passed to the service and returned: the defined scopes, distinct, in enum order, completed once
    // with X.Read for every X.Write. Secrets imply no Configuration scope and management scopes imply nothing. The JSON
    // reads a name in any case, trimmed, and integers as enum values too, also in a string. An Owner may give every
    // scope, so the role rule does not get in the way.
    [Theory]
    [InlineData("""["AnnotationWrite"]""", new[] { MachineScope.AnnotationRead, MachineScope.AnnotationWrite })]
    [InlineData("""["ConfigurationWrite"]""", new[] { MachineScope.ConfigurationRead, MachineScope.ConfigurationWrite })]
    [InlineData("""["SecretsWrite"]""", new[] { MachineScope.SecretsRead, MachineScope.SecretsWrite })]
    [InlineData("""["SecretsRead", "ConfigurationWrite"]""", new[] { MachineScope.ConfigurationRead, MachineScope.ConfigurationWrite, MachineScope.SecretsRead })]
    [InlineData("""["ConfigurationTransfer", "AnnotationRead"]""", new[] { MachineScope.AnnotationRead, MachineScope.ConfigurationTransfer })]
    [InlineData("""["SchemaWrite", "TemplateWrite", "ConfigurationWrite"]""", new[] { MachineScope.ConfigurationRead, MachineScope.ConfigurationWrite, MachineScope.SchemaWrite, MachineScope.TemplateWrite })]
    [InlineData("""["KeyValueManage", "ConfigurationWrite", "AnnotationRead", "KeyValueManage", "ConfigurationWrite"]""", new[] { MachineScope.AnnotationRead, MachineScope.ConfigurationRead, MachineScope.ConfigurationWrite, MachineScope.KeyValueManage })]
    [InlineData("""["annotationwrite", "CONFIGURATIONREAD", "annotationManage"]""", new[] { MachineScope.AnnotationRead, MachineScope.AnnotationWrite, MachineScope.ConfigurationRead, MachineScope.AnnotationManage })]
    [InlineData("""[1, "ConfigurationRead"]""", new[] { MachineScope.AnnotationRead, MachineScope.AnnotationWrite, MachineScope.ConfigurationRead })]
    [InlineData("""[" ConfigurationRead ", "secretsWRITE"]""", new[] { MachineScope.ConfigurationRead, MachineScope.SecretsRead, MachineScope.SecretsWrite })]
    [InlineData("""["3"]""", new[] { MachineScope.ConfigurationRead, MachineScope.ConfigurationWrite })]
    [InlineData("""[" 6 ", "+0", 2]""", new[] { MachineScope.AnnotationRead, MachineScope.ConfigurationRead, MachineScope.ConfigurationTransfer })]
    public async Task PostMachines_Scopes_ArePassedDistinctInEnumOrderWithTheImpliedReads(string list, MachineScope[] expected)
    {
        var access = new RecordingAccess(Machine()) { Role = AccountRole.Owner };
        var http = CreateHttp(access);
        var body = $$"""{ "Organization": "", "Project": "", "Scopes": {{list}} }""";

        var result = await http.PostMachines(ContributorRequest(body), "org1", "proj1");

        result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<MachineAccess>().Scopes.ShouldBe(expected);
        access.Created.ShouldNotBeNull();
        access.Created.Scopes.ShouldBe(expected);
    }

    [Fact]
    public async Task PostMachines_EveryScopeInReverse_IsPassedInEnumOrder()
    {
        var access = new RecordingAccess(Machine()) { Role = AccountRole.Owner };
        var http = CreateHttp(access);
        var model = MachineCreate(null) with { Scopes = MachineScopes.All.Reverse().ToList() };

        await http.PostMachines(ContributorRequest(FunctionTestDoubles.ToJsonBody(model)), "org1", "proj1");

        access.Created.ShouldNotBeNull();
        access.Created.Scopes.ShouldBe(MachineScopes.All);
    }

    // The response carries the scopes as enum names, in enum order: the wire format of the SDKs.
    [Fact]
    public async Task PostMachines_Response_CarriesTheScopesAsEnumNames()
    {
        var access = new RecordingAccess(Machine());
        var http = CreateHttp(access);
        const string body = """{ "Organization": "", "Project": "", "Scopes": ["ConfigurationWrite", "AnnotationRead"] }""";

        var result = await http.PostMachines(ContributorRequest(body), "org1", "proj1");

        using var json = JsonDocument.Parse(FunctionTestDoubles.ToJsonBody(result.ShouldBeOfType<OkObjectResult>().Value));
        json.RootElement.GetProperty("Scopes").EnumerateArray().Select(scope => scope.GetString())
            .ShouldBe(["AnnotationRead", "ConfigurationRead", "ConfigurationWrite"]);
    }

    // A machine is exactly its scopes, so one without a runtime scope can do nothing: a missing list, an empty one and
    // management scopes alone, which grant nothing without the runtime scope of their operation. A body of the old shape
    // has no Scopes; its Scope and ManagementScopes are unknown properties. The 400 comes before the role rule, so a
    // Contributor gets it for management scopes too.
    [Theory]
    [InlineData("""{ "Organization": "", "Project": "" }""")]
    [InlineData("""{ "Organization": "", "Project": "", "Scopes": null }""")]
    [InlineData("""{ "Organization": "", "Project": "", "Scopes": [] }""")]
    [InlineData("""{ "Organization": "", "Project": "", "Scopes": ["ConfigurationTransfer"] }""")]
    [InlineData("""{ "Organization": "", "Project": "", "Scopes": ["ConfigurationTransfer", "SchemaWrite", "TemplateWrite", "AnnotationManage", "KeyValueManage"] }""")]
    [InlineData("""{ "Organization": "", "Project": "", "Scope": "DefaultReadWrite", "ManagementScopes": ["ConfigurationTransfer"] }""")]
    public async Task PostMachines_WithoutARuntimeScope_IsBadRequestAndNoMachineIsCreated(string body)
    {
        var access = new RecordingAccess(Machine());
        var http = CreateHttp(access);

        var result = await http.PostMachines(ContributorRequest(body), "org1", "proj1");

        var error = result.ShouldBeOfType<BadRequestObjectResult>().Value.ShouldBeOfType<Models.ErrorResponse>();
        error.Message.ShouldBe(NoRuntimeScope);
        error.ErrorCode.ShouldBeNull();
        access.Created.ShouldBeNull();
        access.Roles.ShouldBe(RoleLookups("org1.proj1"));
    }

    // The JSON reads integers as enum values, also in a string, so an undefined one reaches the handler; it is named
    // before the list is checked for a runtime scope.
    [Theory]
    [InlineData("[99]", "The machine scope 99 doesn't exist.")]
    [InlineData("""["SchemaWrite", 11]""", "The machine scope 11 doesn't exist.")]
    [InlineData("""["AnnotationRead", -1]""", "The machine scope -1 doesn't exist.")]
    [InlineData("""["99"]""", "The machine scope 99 doesn't exist.")]
    [InlineData("""["AnnotationRead", " -1 "]""", "The machine scope -1 doesn't exist.")]
    public async Task PostMachines_UndefinedScope_IsBadRequestAndNoMachineIsCreated(string list, string message)
    {
        var access = new RecordingAccess(Machine()) { Role = AccountRole.Administrator };
        var http = CreateHttp(access);
        var body = $$"""{ "Organization": "", "Project": "", "Scopes": {{list}} }""";

        var result = await http.PostMachines(ContributorRequest(body), "org1", "proj1");

        var error = result.ShouldBeOfType<BadRequestObjectResult>().Value.ShouldBeOfType<Models.ErrorResponse>();
        error.Message.ShouldBe(message);
        error.ErrorCode.ShouldBeNull();
        access.Created.ShouldBeNull();
    }

    // Spec 4: the creator of a machine can use its credentials, so its scopes may not exceed what the creator may do or
    // grant. Runtime scopes need the Contributor of the route, a secrets scope ContributorWithSecrets, a management scope
    // Administrator; the highest one counts, and the implied reads are part of it (SecretsWrite brings SecretsRead).
    // Below Contributor the route itself refuses. Debug builds (DEV_AUTH) skip the role checks of users, so there every
    // creation passes.
    [Theory]
    [MemberData(nameof(RequestedScopes))]
    public async Task PostMachines_TheScopes_NeedTheRoleOfTheirHighestGroup(MachineScope[] scopes, AccountRole needed, AccountRole role)
    {
        var access = new RecordingAccess(Machine()) { Role = role };
        var http = CreateHttp(access);
        var body = FunctionTestDoubles.ToJsonBody(MachineCreate(null) with { Scopes = scopes });

        if (role >= needed || DevAuth)
        {
            (await http.PostMachines(ContributorRequest(body), "org1", "proj1")).ShouldBeOfType<OkObjectResult>();
            access.Created.ShouldNotBeNull();
            return;
        }

        var exception = await Should.ThrowAsync<AccessDeniedException>(() => http.PostMachines(ContributorRequest(body), "org1", "proj1"));

        exception.ErrorCode.ShouldBe(ErrorCodes.AccessDenied);
        exception.Message.ShouldBe($"No {Refusing(role, needed):G} access to 'org1.proj1'.");
        access.Created.ShouldBeNull();
    }

    // A new secret gives out the scopes of the stored machine, so the reset needs the role they need (spec 4), from one
    // point read of the stored machine. Debug builds (DEV_AUTH) skip the role checks of users, so there every reset passes.
    [Theory]
    [MemberData(nameof(StoredScopes))]
    public async Task PutMachine_TheStoredScopes_NeedTheRoleOfTheirHighestGroup(MachineScope[] stored, AccountRole needed, AccountRole role)
    {
        var access = new RecordingAccess(Machine() with { Scopes = stored }) { Role = role };
        var http = CreateHttp(access);

        if (role >= needed || DevAuth)
        {
            var reset = await http.PutMachine(ContributorRequest(), "org1", "proj1", KeycloakId);

            reset.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<MachineAccess>().AccessKey.ShouldBe("new-secret");
            access.Calls.ShouldBe([$"get:org1/proj1/{KeycloakId}", $"reset:org1/proj1/{KeycloakId}"]);
            return;
        }

        var exception = await Should.ThrowAsync<AccessDeniedException>(() => http.PutMachine(ContributorRequest(), "org1", "proj1", KeycloakId));

        exception.ErrorCode.ShouldBe(ErrorCodes.AccessDenied);
        exception.Message.ShouldBe($"No {Refusing(role, needed):G} access to 'org1.proj1'.");
        access.Calls.ShouldNotContain($"reset:org1/proj1/{KeycloakId}");
    }

    // A machine that is not stored is 404 before the step-up, which a new sign-in cannot change, and the reset is not
    // called; the service answers the same for a machine deleted after this read.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PutMachine_OfAnUnknownMachine_IsNotFoundBeforeTheStepUp(bool stale)
    {
        var access = new RecordingAccess(null);
        var http = CreateHttp(access);
        var request = stale ? ContributorRequest().WithSignIn(TestRequests.StaleSignIn) : ContributorRequest();

        var exception = await Should.ThrowAsync<NotFoundException>(() => http.PutMachine(request, "org1", "proj1", KeycloakId));

        exception.Message.ShouldBe($"The machine access {KeycloakId} has not been found.");
        access.Calls.ShouldBe([$"get:org1/proj1/{KeycloakId}"]);
    }

    // A Certificate machine has no key to reset: the router refuses it, and the answer is a coded 400 that no retry
    // changes, not a 500 (424-102).
    [Fact]
    public async Task PutMachine_OfACertificateMachine_IsBadRequestWithMachineAccessNotSupported()
    {
        var access = new RecordingAccess(Machine() with { CredentialKind = MachineCredentialKind.Certificate })
        {
            Refusal = new MachineAccessNotSupportedException(PolicyAwareMachineAccessService.CertificateResetNotSupportedMessage),
        };
        var http = CreateHttp(access);

        var result = await http.PutMachine(ContributorRequest(), "org1", "proj1", KeycloakId);

        var error = ShouldBeMachineAccessNotSupported(result);
        error.Message.ShouldBe(PolicyAwareMachineAccessService.CertificateResetNotSupportedMessage);
        access.Calls.ShouldBe([$"get:org1/proj1/{KeycloakId}", $"reset:org1/proj1/{KeycloakId}"]);
    }

    // Create answers the same refusal with the same coded 400.
    [Fact]
    public async Task PostMachines_OfAKindTheProjectDoesNotEnable_IsBadRequestWithMachineAccessNotSupported()
    {
        const string message = "The credential kind Federated is not enabled in the project org1.proj1.";
        var access = new RecordingAccess(Machine()) { Refusal = new MachineAccessNotSupportedException(message) };
        var http = CreateHttp(access);

        var result = await http.PostMachines(ContributorRequest(FunctionTestDoubles.ToJsonBody(MachineCreate(null))), "org1", "proj1");

        ShouldBeMachineAccessNotSupported(result).Message.ShouldBe(message);
        access.Calls.ShouldBe(["create:org1/proj1"]);
    }

    // A kind the deployment does not configure is no fault of the request: the handler leaves it to the middleware,
    // which answers 501 MachineAccessNotConfigured.
    [Fact]
    public async Task DeleteMachine_OfAKindTheDeploymentDoesNotConfigure_IsLeftToTheMiddleware()
    {
        var refusal = new FeatureNotConfiguredException("ClientCredentials machine access is not configured for this deployment.", ErrorCodes.MachineAccessNotConfigured);
        var access = new RecordingAccess(Machine()) { Refusal = refusal };
        var http = CreateHttp(access);

        var exception = await Should.ThrowAsync<FeatureNotConfiguredException>(() => http.DeleteMachine(ContributorRequest(), "org1", "proj1", KeycloakId));

        exception.ShouldBeSameAs(refusal);
        access.Calls.ShouldBe([$"get:org1/proj1/{KeycloakId}", $"delete:org1/proj1/{KeycloakId}"]);
    }

    // Deleting a machine stops whatever runs with its scopes, so it needs the role they need, as the reset does, from
    // one point read of the stored machine. Debug builds (DEV_AUTH) skip the role checks of users, so there every
    // delete passes.
    [Theory]
    [MemberData(nameof(StoredScopes))]
    public async Task DeleteMachine_TheStoredScopes_NeedTheRoleOfTheirHighestGroup(MachineScope[] stored, AccountRole needed, AccountRole role)
    {
        var access = new RecordingAccess(Machine() with { Scopes = stored }) { Role = role };
        var http = CreateHttp(access);

        if (role >= needed || DevAuth)
        {
            (await http.DeleteMachine(ContributorRequest(), "org1", "proj1", KeycloakId)).ShouldBeOfType<OkResult>();

            access.Calls.ShouldBe([$"get:org1/proj1/{KeycloakId}", $"delete:org1/proj1/{KeycloakId}"]);
            return;
        }

        var exception = await Should.ThrowAsync<AccessDeniedException>(() => http.DeleteMachine(ContributorRequest(), "org1", "proj1", KeycloakId));

        exception.ErrorCode.ShouldBe(ErrorCodes.AccessDenied);
        exception.Message.ShouldBe($"No {Refusing(role, needed):G} access to 'org1.proj1'.");
        access.Calls.ShouldNotContain($"delete:org1/proj1/{KeycloakId}");
    }

    // A machine that is not stored has no scopes to check; the delete answers as it always did.
    [Fact]
    public async Task DeleteMachine_OfAnUnknownMachine_IsNotFound()
    {
        var access = new RecordingAccess(null);
        var http = CreateHttp(access);

        (await http.DeleteMachine(ContributorRequest(), "org1", "proj1", KeycloakId)).ShouldBeOfType<NotFoundResult>();

        access.Calls.ShouldBe([$"get:org1/proj1/{KeycloakId}", $"delete:org1/proj1/{KeycloakId}"]);
    }

    // An actor under NoSecretReveal may not give out what reads secrets: the credentials of a new machine with a Secrets
    // scope would enter its context. Refused in every build, before the machine is created.
    [Theory]
    [MemberData(nameof(SecretReadingScopes))]
    public async Task PostMachines_WithASecretsScope_ThroughARestrictedActor_IsActorRestricted(MachineScope[] scopes)
    {
        var access = new RecordingAccess(Machine()) { Role = AccountRole.ContributorWithSecrets };
        var http = CreateHttp(access);
        var body = FunctionTestDoubles.ToJsonBody(MachineCreate(null) with { Scopes = scopes });

        var exception = await Should.ThrowAsync<AccessDeniedException>(() => http.PostMachines(RestrictedActorRequest("POST", body), "org1", "proj1"));

        exception.ErrorCode.ShouldBe(ErrorCodes.ActorRestricted);
        access.Created.ShouldBeNull();
    }

    [Fact]
    public async Task PostMachines_WithoutASecretsScope_ThroughARestrictedActor_IsCreated()
    {
        var access = new RecordingAccess(Machine()) { Role = AccountRole.ContributorWithSecrets };
        var http = CreateHttp(access);
        var body = FunctionTestDoubles.ToJsonBody(MachineCreate(null));

        (await http.PostMachines(RestrictedActorRequest("POST", body), "org1", "proj1")).ShouldBeOfType<OkObjectResult>();

        access.Created.ShouldNotBeNull().Scopes.ShouldBe([MachineScope.ConfigurationRead]);
    }

    // An actor that allows secrets (no NoSecretReveal) gives out what the user's role may.
    [Fact]
    public async Task PostMachines_WithASecretsScope_ThroughAnActorThatAllowsSecrets_IsCreated()
    {
        var access = new RecordingAccess(Machine()) { Role = AccountRole.ContributorWithSecrets };
        var http = CreateHttp(access);
        var body = FunctionTestDoubles.ToJsonBody(MachineCreate(null) with { Scopes = [MachineScope.ConfigurationRead, MachineScope.SecretsRead] });

        (await http.PostMachines(TestRequests.DelegatedUser([], "POST", body), "org1", "proj1")).ShouldBeOfType<OkObjectResult>();

        access.Created.ShouldNotBeNull();
    }

    // A reset gives out new credentials of the stored scopes, so through a restricted actor it is refused for a machine
    // with a Secrets scope; the delete gives nothing out and passes.
    [Fact]
    public async Task ResetAndDelete_OfASecretsMachine_ThroughARestrictedActor_RefuseOnlyTheReset()
    {
        var access = new RecordingAccess(Machine() with { Scopes = [MachineScope.ConfigurationRead, MachineScope.SecretsRead] }) { Role = AccountRole.ContributorWithSecrets };
        var http = CreateHttp(access);

        var exception = await Should.ThrowAsync<AccessDeniedException>(() => http.PutMachine(RestrictedActorRequest("PUT"), "org1", "proj1", KeycloakId));

        exception.ErrorCode.ShouldBe(ErrorCodes.ActorRestricted);
        access.Calls.ShouldBe([$"get:org1/proj1/{KeycloakId}"]);

        (await http.DeleteMachine(RestrictedActorRequest("DELETE"), "org1", "proj1", KeycloakId)).ShouldBeOfType<OkResult>();

        access.Calls.ShouldBe([$"get:org1/proj1/{KeycloakId}", $"get:org1/proj1/{KeycloakId}", $"delete:org1/proj1/{KeycloakId}"]);
    }

    // New credentials need a recent sign-in (Auth:StepUp), in every build, after the role checks and before anything is
    // created or reset; the delete gives nothing out and passes (424-264).
    [Fact]
    public async Task CreateAndReset_WithAStaleSignIn_RequireAStepUp_DeleteDoesNot()
    {
        var access = new RecordingAccess(Machine()) { Role = AccountRole.ContributorWithSecrets };
        var http = CreateHttp(access);
        var body = FunctionTestDoubles.ToJsonBody(MachineCreate(null));

        await UserOnlyRoutes.ShouldRequireStepUpAsync(() => http.PostMachines(ContributorRequest(body).WithSignIn(TestRequests.StaleSignIn), "org1", "proj1"));
        await UserOnlyRoutes.ShouldRequireStepUpAsync(() => http.PutMachine(ContributorRequest().WithSignIn(TestRequests.StaleSignIn), "org1", "proj1", KeycloakId));

        access.Created.ShouldBeNull();
        access.Calls.ShouldNotContain(call => call.StartsWith("reset:", StringComparison.Ordinal));

        (await http.DeleteMachine(ContributorRequest().WithSignIn(TestRequests.StaleSignIn), "org1", "proj1", KeycloakId)).ShouldBeOfType<OkResult>();
    }

    [Fact]
    public async Task CreateAndReset_WithARecentSignIn_GiveOutTheCredentials()
    {
        var access = new RecordingAccess(Machine()) { Role = AccountRole.ContributorWithSecrets };
        var http = CreateHttp(access);
        var body = FunctionTestDoubles.ToJsonBody(MachineCreate(null));

        (await http.PostMachines(ContributorRequest(body), "org1", "proj1")).ShouldBeOfType<OkObjectResult>();
        (await http.PutMachine(ContributorRequest(), "org1", "proj1", KeycloakId)).ShouldBeOfType<OkObjectResult>();

        access.Created.ShouldNotBeNull();
    }

    [Fact]
    public async Task PutMachine_OfAMachineWithoutASecretsScope_ThroughARestrictedActor_IsReset()
    {
        var access = new RecordingAccess(Machine()) { Role = AccountRole.ContributorWithSecrets };
        var http = CreateHttp(access);

        var reset = await http.PutMachine(RestrictedActorRequest("PUT"), "org1", "proj1", KeycloakId);

        reset.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<MachineAccess>().AccessKey.ShouldBe("new-secret");
        access.Calls.ShouldBe([$"get:org1/proj1/{KeycloakId}", $"reset:org1/proj1/{KeycloakId}"]);
    }

    // The role check comes first: without ContributorWithSecrets a restricted actor is refused like a direct call
    // (AccessDenied). Debug builds (DEV_AUTH) skip the role checks of users, so there the actor's restriction refuses.
    [Theory]
    [InlineData(AccountRole.Reader)]
    [InlineData(AccountRole.Contributor)]
    public async Task SecretsMachine_ThroughARestrictedActorWithoutTheRole_IsRefusedForTheRoleFirst(AccountRole role)
    {
        var access = new RecordingAccess(Machine() with { Scopes = [MachineScope.ConfigurationRead, MachineScope.SecretsRead] }) { Role = role };
        var http = CreateHttp(access);
        var body = FunctionTestDoubles.ToJsonBody(MachineCreate(null) with { Scopes = [MachineScope.SecretsRead] });
        var expected = DevAuth ? ErrorCodes.ActorRestricted : ErrorCodes.AccessDenied;

        (await Should.ThrowAsync<AccessDeniedException>(() => http.PostMachines(RestrictedActorRequest("POST", body), "org1", "proj1")))
            .ErrorCode.ShouldBe(expected);
        (await Should.ThrowAsync<AccessDeniedException>(() => http.PutMachine(RestrictedActorRequest("PUT"), "org1", "proj1", KeycloakId)))
            .ErrorCode.ShouldBe(expected);

        access.Created.ShouldBeNull();
        access.Calls.ShouldNotContain($"reset:org1/proj1/{KeycloakId}");
    }

    // Spec 4: reading and listing a machine stay at Contributor, whatever its scopes; below Contributor the delete is
    // refused by its route first, before the machine is read. Debug builds (DEV_AUTH) skip the role checks of users.
    [Theory]
    [InlineData(AccountRole.Reader, false)]
    [InlineData(AccountRole.Contributor, true)]
    public async Task GetAndList_OfAMachineWithEveryScope_NeedOnlyAContributor(AccountRole role, bool allowed)
    {
        var access = new RecordingAccess(Machine() with { Scopes = MachineScopes.All }) { Role = role };
        var http = CreateHttp(access);

        if (allowed || DevAuth)
        {
            (await http.GetMachines(ContributorRequest(), "org1", "proj1")).ShouldBeOfType<OkObjectResult>();
            (await http.GetMachine(ContributorRequest(), "org1", "proj1", KeycloakId)).ShouldBeOfType<OkObjectResult>();

            access.Calls.ShouldBe(["list:org1/proj1", $"get:org1/proj1/{KeycloakId}"]);
            access.Roles.ShouldBe(RoleLookups("org1.proj1", "org1.proj1"));
            return;
        }

        foreach (var call in new Func<Task>[]
                 {
                     () => http.GetMachines(ContributorRequest(), "org1", "proj1"),
                     () => http.GetMachine(ContributorRequest(), "org1", "proj1", KeycloakId),
                     () => http.DeleteMachine(ContributorRequest(), "org1", "proj1", KeycloakId),
                 })
        {
            (await Should.ThrowAsync<AccessDeniedException>(call)).Message.ShouldBe("No Contributor access to 'org1.proj1'.");
        }

        access.Calls.ShouldBeEmpty();
    }

    // 424-164: the machine list and a machine need a Contributor, and below it a user gets 403 AccessDenied before a
    // machine is read. The role checks of a Release build run here in every build (UserRoleChecks), as a Debug build
    // (DEV_AUTH) skips them and served the list to a Reader of the admin UI.
    [Theory]
    [InlineData(AccountRole.None, false)]
    [InlineData(AccountRole.Reader, false)]
    [InlineData(AccountRole.Contributor, true)]
    [InlineData(AccountRole.ContributorWithSecrets, true)]
    [InlineData(AccountRole.Administrator, true)]
    [InlineData(AccountRole.Owner, true)]
    public async Task ListAndGet_RoleChecksEnforced_NeedAContributorInEveryBuild(AccountRole role, bool allowed)
    {
        using var roleChecks = UserRoleChecks.Enforce();
        var access = new RecordingAccess(Machine()) { Role = role };
        var http = CreateHttp(access);

        if (allowed)
        {
            (await http.GetMachines(ContributorRequest(), "org1", "proj1")).ShouldBeOfType<OkObjectResult>();
            (await http.GetMachine(ContributorRequest(), "org1", "proj1", KeycloakId)).ShouldBeOfType<OkObjectResult>();

            access.Calls.ShouldBe(["list:org1/proj1", $"get:org1/proj1/{KeycloakId}"]);
            access.Roles.ShouldBe(["org1.proj1", "org1.proj1"]);
            return;
        }

        foreach (var call in new Func<Task>[]
                 {
                     () => http.GetMachines(ContributorRequest(), "org1", "proj1"),
                     () => http.GetMachine(ContributorRequest(), "org1", "proj1", KeycloakId),
                 })
        {
            var denied = await Should.ThrowAsync<AccessDeniedException>(call);
            denied.Message.ShouldBe("No Contributor access to 'org1.proj1'.");

            var response = ErrorResponseMapping.ToActionResult(denied).ShouldBeOfType<ObjectResult>();
            response.StatusCode.ShouldBe((int)HttpStatusCode.Forbidden);
            response.Value.ShouldBeOfType<Models.ErrorResponse>().ErrorCode.ShouldBe(ErrorCodes.AccessDenied);
        }

        access.Calls.ShouldBeEmpty();
        access.Roles.ShouldBe(["org1.proj1", "org1.proj1"]);
    }

    // Machines are managed by users (spec 7.4): every machine route refuses a machine in every build, also one whose
    // credentials carry every scope and User.Impersonation, before a machine or a policy is read.
    [Fact]
    public async Task MachineRoutes_Machine_IsAccessDeniedInEveryBuild()
    {
        var access = new RecordingAccess(Machine()) { Role = AccountRole.Owner };
        var store = new PolicyStore();
        var http = CreateHttp(access, store);
        var create = FunctionTestDoubles.ToJsonBody(MachineCreate(null));
        var policy = FunctionTestDoubles.ToJsonBody(new MachineAuthenticationPolicy { CredentialKind = MachineCredentialKind.ApiKey });

        await UserOnlyRoutes.ShouldRefuseMachineAsync(() => http.GetMachines(UserOnlyRoutes.Machine(), "org1", "proj1"));
        await UserOnlyRoutes.ShouldRefuseMachineAsync(() => http.GetMachine(UserOnlyRoutes.Machine(), "org1", "proj1", KeycloakId));
        await UserOnlyRoutes.ShouldRefuseMachineAsync(() => http.PostMachines(UserOnlyRoutes.Machine("POST", create), "org1", "proj1"));
        await UserOnlyRoutes.ShouldRefuseMachineAsync(() => http.PutMachine(UserOnlyRoutes.Machine("PUT"), "org1", "proj1", KeycloakId));
        await UserOnlyRoutes.ShouldRefuseMachineAsync(() => http.DeleteMachine(UserOnlyRoutes.Machine("DELETE"), "org1", "proj1", KeycloakId));
        await UserOnlyRoutes.ShouldRefuseMachineAsync(() => http.GetMachineAuthentication(UserOnlyRoutes.Machine(), "org1.proj1"));
        await UserOnlyRoutes.ShouldRefuseMachineAsync(() => http.PutMachineAuthentication(UserOnlyRoutes.Machine("PUT", policy), "org1.proj1"));

        access.Calls.ShouldBeEmpty();
        access.Roles.ShouldBeEmpty();
        access.Created.ShouldBeNull();
        store.Reads.ShouldBeEmpty();
        store.Stored.ShouldBeNull();
    }

    // Data scopes in a user token do not stand in for User.Impersonation: 401 in Release builds. Debug builds (DEV_AUTH)
    // skip the check and serve the request.
    [Fact]
    public async Task PostMachines_TokenThatDoesNotActForAUser_IsUnauthorized()
    {
        var access = new RecordingAccess(Machine()) { Role = AccountRole.Owner };
        var http = CreateHttp(access);
        var request = UserOnlyRoutes.NotActingForAUser("POST", FunctionTestDoubles.ToJsonBody(MachineCreate(null)));

        if (DevAuth)
        {
            (await http.PostMachines(request, "org1", "proj1")).ShouldBeOfType<OkObjectResult>();
            return;
        }

        var exception = await Should.ThrowAsync<SecurityTokenException>(() => http.PostMachines(request, "org1", "proj1"));

        exception.Message.ShouldBe(UserOnlyRoutes.NotActingForAUserMessage);
        access.Created.ShouldBeNull();
        access.Roles.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("", "The machine authentication policy is missing.")]
    [InlineData("null", "The machine authentication policy is missing.")]
    [InlineData("[1, 2]", "The request body is not a machine authentication policy (at $).")]
    public async Task PutMachineAuthentication_MissingOrInvalidBody_IsBadRequestAndNotStored(string body, string message)
    {
        var store = new PolicyStore();
        var http = CreateHttp(Administrator(), store);

        var result = await http.PutMachineAuthentication(ContributorRequest(body), "org1.proj1");

        var error = result.ShouldBeOfType<BadRequestObjectResult>().Value.ShouldBeOfType<Models.ErrorResponse>();
        error.Message.ShouldBe(message);
        error.ErrorCode.ShouldBeNull();
        store.Stored.ShouldBeNull();
    }

    // The coded 400 of a refused machine operation, without exception details.
    private static Models.ErrorResponse ShouldBeMachineAccessNotSupported(IActionResult result)
    {
        var badRequest = result.ShouldBeOfType<ObjectResult>();
        badRequest.StatusCode.ShouldBe((int)HttpStatusCode.BadRequest);
        var error = badRequest.Value.ShouldBeOfType<Models.ErrorResponse>();
        error.ErrorCode.ShouldBe(ErrorCodes.MachineAccessNotSupported);
        error.Error.ShouldBeNull();
        return error;
    }

    private static AccessHttp CreateHttp(RecordingAccess access, IMachineAuthenticationPolicyStore? policyStore = null, IKeyValuePolicyStore? keyValuePolicies = null, MachineCredentialKind[]? turnedOff = null, IOrganizationPlans? plans = null)
    {
        var options = new MachineAuthenticationOptions
        {
            DefaultCredentialKind = MachineCredentialKind.Certificate,
            CertificateLifetimeDays = 180,
            DisabledCredentialKinds = turnedOff ?? [],
        };

        return new AccessHttp(access, FunctionTestDoubles.ApiJsonOptions, NullLogger<AccessHttp>.Instance, policyStore: policyStore, availability: new AppSettingsAvailability(options), keyValuePolicies: keyValuePolicies, plans: plans);
    }

    private static RecordingAccess Administrator() => new(Machine()) { Role = AccountRole.Administrator };

    private static TheoryData<MachineScope[], AccountRole, AccountRole> WithEveryRole(params (MachineScope[] Scopes, AccountRole Needed)[] rows)
    {
        var cases = new TheoryData<MachineScope[], AccountRole, AccountRole>();

        foreach (var (scopes, needed) in rows)
        {
            foreach (var role in new[] { AccountRole.Reader, AccountRole.Contributor, AccountRole.ContributorWithSecrets, AccountRole.Administrator, AccountRole.Owner })
            {
                cases.Add(scopes, needed, role);
            }
        }

        return cases;
    }

    // The role a refusal names: the Contributor of the route comes first, then the role of the scopes.
    private static AccountRole Refusing(AccountRole role, AccountRole needed) => role < AccountRole.Contributor ? AccountRole.Contributor : needed;

    // The role lookups of the user checks: Release builds make them, Debug builds (DEV_AUTH) skip them.
    private static string[] RoleLookups(params string[] accessPointKeys) => DevAuth ? [] : accessPointKeys;

    // A user's request (the role is the one of RecordingAccess); a body goes as JSON, with its content type.
    private static TestHttpRequestData ContributorRequest(string? body = null)
    {
        var services = FunctionTestDoubles.RequestServices;
        var headers = body is null ? null : FunctionTestDoubles.JsonContentType();
        var (context, request) = FunctionTestDoubles.CreateRequest(services, headers, body: body);
        context.Items[FunctionContextItemKeys.CachedClaims] = new List<Claim>
        {
            new("sub", "user-1"),
            new("scp", Scopes.User.Impersonation),
        };
        context.Items[FunctionContextItemKeys.SignInRecency] = TestRequests.RecentSignIn;
        return request;
    }

    // A user's request through the actor mcp under NoSecretReveal (the role is the one of RecordingAccess).
    private static TestHttpRequestData RestrictedActorRequest(string method = "GET", string? body = null)
    {
        return TestRequests.DelegatedUser([ActorRestrictions.NoSecretReveal], method, body);
    }

    private static MachineAccess Machine()
    {
        return new MachineAccess
        {
            Id = KeycloakId,
            ObjectId = "6f1c2d3e-4a5b-4c6d-8e7f-901a2b3c4d5e",
            AccessKey = "kc-***",
            Scopes = [MachineScope.AnnotationRead, MachineScope.ConfigurationRead],
            CredentialKind = MachineCredentialKind.ClientCredentials,
        };
    }

    // The route decides the organization and project; the body ones are left empty.
    private static MachineAccessCreate MachineCreate(string? annotationKey)
    {
        return new MachineAccessCreate
        {
            Organization = string.Empty,
            Project = string.Empty,
            Scopes = [MachineScope.ConfigurationRead],
            AnnotationKey = annotationKey,
        };
    }

    private sealed class PolicyStore : IMachineAuthenticationPolicyStore
    {
        public MachineAuthenticationPolicy? Stored { get; set; }

        // What a cached read answers instead of the stored policy, when set.
        public MachineAuthenticationPolicy? Cached { get; init; }

        // The caller of the last write; null while nothing was stored.
        public AccessCaller? Caller { get; private set; }

        // What the last write was bound to; null for a write that always wins.
        public MachineAuthenticationPrecondition? Expected { get; private set; }

        // A change of somebody else right before a write.
        public Action? BeforeSet { get; set; }

        public List<string> Reads { get; } = [];

        public Task<MachineAuthenticationPolicy?> GetAsync(string organization, string project)
        {
            Reads.Add($"{organization}.{project}");
            return Task.FromResult(Cached ?? Stored);
        }

        public Task<MachineAuthenticationPolicy?> GetCurrentAsync(string organization, string project)
        {
            Reads.Add($"{organization}.{project}");
            return Task.FromResult(Stored);
        }

        // The stored policies of the tests are never changed in place, so another one is another reference.
        public Task SetAsync(string organization, string project, MachineAuthenticationPolicy policy, AccessCaller caller, MachineAuthenticationPrecondition? expected = null)
        {
            BeforeSet?.Invoke();

            if (expected is not null && expected.Policy != (Stored ?? new MachineAuthenticationPolicy()))
            {
                return Task.FromException(new ConflictException("The machine authentication policy was changed concurrently."));
            }

            Expected = expected;
            Stored = policy;
            Caller = caller;
            return Task.CompletedTask;
        }
    }

    // One stored machine, or none. The role lookups of the user checks are kept apart from the machine calls, so the
    // calls compare alike in Debug and Release builds.
    private sealed class RecordingAccess(MachineAccess? machine) : IAccessService
    {
        public List<string> Calls { get; } = [];

        // The access points whose role the user checks looked up, one entry per check.
        public List<string> Roles { get; } = [];

        // The role of every account; checked in Release builds only.
        public AccountRole Role { get; init; } = AccountRole.Contributor;

        // The model the handler passed to CreateMachineAccessAsync; null while no machine was created.
        public MachineAccessCreate? Created { get; private set; }

        // Thrown by create, reset and delete after they record their call, as a service refuses an operation.
        public Exception? Refusal { get; init; }

        // The caller of every create, reset and delete, in order.
        public List<AccessCaller> Callers { get; } = [];

        public Task<AccountRole> GetAccountRoleAsync(string accountId, string accessPointKey)
        {
            Roles.Add(accessPointKey);
            return Task.FromResult(Role);
        }

        public Task<MachineAccess?> GetMachineAccessAsync(string organization, string project, string id)
        {
            Calls.Add($"get:{organization}/{project}/{id}");
            return Task.FromResult(machine);
        }

        public Task<IEnumerable<MachineAccess>> GetMachineAccessesAsync(string organization, string project)
        {
            Calls.Add($"list:{organization}/{project}");
            return Task.FromResult<IEnumerable<MachineAccess>>(machine is null ? [] : [machine]);
        }

        // As the Cosmos service: an unknown machine is not found.
        public Task<MachineAccess> ResetMachineAccessAsync(string organization, string project, string appId, AccessCaller caller)
        {
            Calls.Add($"reset:{organization}/{project}/{appId}");
            Callers.Add(caller);

            if (Refusal is not null)
            {
                return Task.FromException<MachineAccess>(Refusal);
            }

            return machine is null
                ? Task.FromException<MachineAccess>(new NotFoundException($"The machine access {appId} has not been found."))
                : Task.FromResult(machine with { AccessKey = "new-secret" });
        }

        // As the Cosmos service: an unknown machine is not deleted.
        public Task<bool> DeleteMachineAccessAsync(string organization, string project, string appId, AccessCaller caller)
        {
            Calls.Add($"delete:{organization}/{project}/{appId}");
            Callers.Add(caller);
            return Refusal is null ? Task.FromResult(machine is not null) : Task.FromException<bool>(Refusal);
        }

        // Every service returns exactly the requested scopes (spec 3.5).
        public Task<MachineAccess> CreateMachineAccessAsync(MachineAccessCreate model, AccessCaller caller)
        {
            Calls.Add($"create:{model.Organization}/{model.Project}");
            Callers.Add(caller);

            if (Refusal is not null)
            {
                return Task.FromException<MachineAccess>(Refusal);
            }

            Created = model;
            return Task.FromResult((machine ?? Machine()) with { Scopes = model.Scopes ?? [], AnnotationKey = model.AnnotationKey });
        }

        public Task<Account?> GetAccountAsync(string id) => throw new NotImplementedException();

        public Task<Account> CreateAccountAsync(AccountCreate model, AccessCaller caller) => throw new NotImplementedException();

        public Task<IEnumerable<AccessPoint>> GetAccessPointsAsync(string accountId) => throw new NotImplementedException();

        public Task<AccessPoint?> GetAccessPointAsync(string key) => throw new NotImplementedException();

        public Task<AccessPoint> CreateAccessPointAsync(AccessPointCreate model, AccessCaller caller) => throw new NotImplementedException();

        public Task<bool> GrantPermissionAsync(Permission model, AccessCaller caller) => throw new NotImplementedException();

        public Task<bool> RevokePermissionAsync(Permission model, AccessCaller caller) => throw new NotImplementedException();

        public Task<bool> VerifyAccessForMachineAsync(string organization, string project, string appId) => throw new NotImplementedException();

        public Task<IReadOnlyList<AccessPointMember>> GetMembersAsync(string accessPointKey, string actorId) => throw new NotImplementedException();

        public Task<AccessPointMember> SetMemberRoleAsync(string accessPointKey, string accountId, AccountRole role, AccessCaller caller) => throw new NotImplementedException();

        public Task RemoveMemberAsync(string accessPointKey, string accountId, AccessCaller caller) => throw new NotImplementedException();

        public Task<AccountRole> JoinAccessPointAsync(string accessPointKey, string accountId, AccountRole role, AccessCaller caller, string? detail = null) => throw new NotImplementedException();
    }
}
