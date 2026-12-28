using System.Net;

using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Api.ErrorHandling;
using _42.Platform.Storyteller.Api.ErrorReporting;
using _42.Platform.Storyteller.Api.Security;
using _42.Platform.Storyteller.Api.V1;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace _42.Platform.Storyteller.Api.Functions.UnitTests;

// The restriction ReadOnlyWithoutConsent (424-335): the client app may only read, but a write consent of the person lets it
// change the content of one project. The consent is read for each such write, for exactly this account, actor, client and
// project; everything no consent covers is refused before it is read. The project of the route is acme.web in every request.
public partial class ActorRestrictionMiddlewareTests
{
    // Every function that takes a method other than GET, HEAD or OPTIONS is decided by exactly one list, with and without a
    // consent, so a new write route is refused (WriteConsentNotEnough) until somebody adds it to WriteConsentOperations.
    // Only a write of that list reads the consent.
    [Fact]
    public async Task WithoutConsent_EveryFunctionThatTakesAChangingMethod_IsDecidedByItsList()
    {
        var covered = new List<string>();
        var notCovered = new List<string>();

        foreach (var (name, trigger) in FunctionTransactionNames.All.Where(function => function.Value.Kind == "http"))
        {
            foreach (var method in trigger.Methods)
            {
                var what = $"{method} {name}";
                var none = new RecordingWriteConsents();
                var given = new RecordingWriteConsents { Consents = { RecordingWriteConsents.Consent() } };
                var withoutConsent = await RefusalAsync(WithoutConsent(name, method, none));
                var withConsent = await RefusalAsync(WithoutConsent(name, method, given));

                if (!ReadMethods.Contains(method, StringComparer.Ordinal) && WriteConsentOperations.All.Contains(name))
                {
                    withoutConsent.ShouldBe(ErrorCodes.WriteConsentRequired, what);
                    withConsent.ShouldBeNull(what);
                    none.Calls.ShouldHaveSingleItem(what);
                    given.Calls.ShouldHaveSingleItem(what);
                    covered.Add(name);
                    continue;
                }

                var expected = ReadMethods.Contains(method, StringComparer.Ordinal) || ReadOnlyOperations.All.Contains(name) || name == nameof(WriteConsentsHttp.RequestWriteConsent)
                    ? null
                    : ActorRefusedOperations.All.Contains(name) ? ErrorCodes.ActorRestricted : ErrorCodes.WriteConsentNotEnough;

                withoutConsent.ShouldBe(expected, what);
                withConsent.ShouldBe(expected, what);
                none.Calls.ShouldBeEmpty(what);
                given.Calls.ShouldBeEmpty(what);

                if (expected == ErrorCodes.WriteConsentNotEnough)
                {
                    notCovered.Add(name);
                }
            }
        }

        covered.Distinct().ShouldBe(WriteConsentOperations.All, ignoreOrder: true);
        notCovered.ShouldContain(nameof(AccessHttp.PostMachines));
        notCovered.ShouldContain(nameof(AnnotationsHttp.PurgeAnnotation));
        notCovered.ShouldContain(nameof(KeyValuesHttp.ImportKeyValues));
        notCovered.ShouldContain(nameof(ViewTransferHttp.StartViewImport));
        notCovered.ShouldContain(nameof(TemplateHttp.DeleteTemplate));
    }

    // What a consent covers (section 4 of the spec): existing functions that only change and are in no other list. The route
    // of each names the organization and the project, because the consent is read for these. The names are the operation ids,
    // by which the 403 of the document names the consent.
    [Fact]
    public void WriteConsentOperations_AreExistingWritesOfOneProject()
    {
        WriteConsentOperations.All.ShouldBe(
            [
                Definitions.RouteIds.Annotations.SetAnnotation,
                Definitions.RouteIds.Annotations.PatchAnnotation,
                Definitions.RouteIds.Annotations.SetAnnotations,
                Definitions.RouteIds.Annotations.SetAnnotationsSimple,
                Definitions.RouteIds.Annotations.DeleteAnnotation,
                Definitions.RouteIds.Annotations.RestoreAnnotations,
                Definitions.RouteIds.Configuration.SetConfiguration,
                Definitions.RouteIds.Configuration.PatchConfiguration,
                Definitions.RouteIds.Configuration.DeleteConfiguration,
                Definitions.RouteIds.Configuration.RestoreConfigurationVersion,
                Definitions.RouteIds.ConfigurationSchema.SetConfigurationSchema,
                Definitions.RouteIds.ConfigurationSchema.SetAnnotationSchema,
                Definitions.RouteIds.ConfigurationSchema.SetDescendantTypeSchema,
                Definitions.RouteIds.ConfigurationSchema.RestoreSchemaVersion,
                Definitions.RouteIds.ConfigurationSchema.RestoreAnnotationSchemaVersion,
                Definitions.RouteIds.ConfigurationSchema.RestoreDescendantTypeSchemaVersion,
                Definitions.RouteIds.Template.SetTemplate,
                Definitions.RouteIds.Template.PatchTemplate,
                Definitions.RouteIds.Template.RestoreTemplateVersion,
                Definitions.RouteIds.KeyValues.SetKeyValue,
                Definitions.RouteIds.KeyValues.DeleteKeyValue,
            ],
            ignoreOrder: true);

        foreach (var name in WriteConsentOperations.All)
        {
            FunctionTransactionNames.All.TryGetValue(name, out var trigger).ShouldBeTrue(name);
            trigger!.Kind.ShouldBe("http", name);
            trigger.Methods.ShouldNotBeEmpty(name);
            trigger.Methods.ShouldAllBe(method => !ReadMethods.Contains(method, StringComparer.Ordinal), name);
            ReadOnlyOperations.All.ShouldNotContain(name);
            ActorRefusedOperations.All.ShouldNotContain(name);
            name.ShouldNotBe(WriteConsentOperations.Request);
            RouteNames.Of(name).ShouldContain(RouteNames.Organization, name);
            RouteNames.Of(name).ShouldContain(RouteNames.Project, name);
        }
    }

    // The party is the one of the token, and the project the one of the route: another project in the query or in the body
    // changes nothing, so an app can't use the consent of one project for a write in another.
    [Fact]
    public async Task WithoutConsent_TheConsentIsReadForTheTokenAndTheRoute()
    {
        var consents = new RecordingWriteConsents { Consents = { RecordingWriteConsents.Consent() } };
        var request = TestRequests.DelegatedUser(
            [ActorRestrictions.NoSecretReveal, ActorRestrictions.ReadOnlyWithoutConsent],
            "PUT",
            """{"Organization":"globex","Project":"app"}""",
            TestRequests.ClientId);
        OnFunction(request, nameof(ConfigurationHttp.SetConfiguration), consents);
        request.Query[RouteNames.Organization] = "globex";
        request.Query[RouteNames.Project] = "app";

        (await RefusalAsync(request)).ShouldBeNull();

        consents.Calls.ShouldBe([$"consent:{TestRequests.UserId} {TestRequests.ActorId} {TestRequests.ClientId} acme.web"]);
    }

    [Theory]
    [InlineData("user-2", TestRequests.ActorId, TestRequests.ClientId, "acme", "web")]
    [InlineData(TestRequests.UserId, "other-actor", TestRequests.ClientId, "acme", "web")]
    [InlineData(TestRequests.UserId, TestRequests.ActorId, "client_other", "acme", "web")]
    [InlineData(TestRequests.UserId, TestRequests.ActorId, TestRequests.ClientId, "globex", "web")]
    [InlineData(TestRequests.UserId, TestRequests.ActorId, TestRequests.ClientId, "acme", "api")]
    public async Task WithoutConsent_AConsentForSomethingElse_DoesNotHelp(string accountId, string actorId, string clientId, string organization, string project)
    {
        var other = RecordingWriteConsents.Consent(new WriteConsentParty(accountId, actorId, clientId, organization, project));
        var consents = new RecordingWriteConsents { Consents = { other } };

        (await RefusalAsync(WithoutConsent(nameof(AnnotationsHttp.SetAnnotation), "PUT", consents))).ShouldBe(ErrorCodes.WriteConsentRequired);
    }

    // The refusal names the project, so the app knows what to ask for, and it is logged as every refused write.
    [Fact]
    public async Task WithoutConsent_IsRefused_WithTheProjectAndALoggedWarning()
    {
        var logger = new CapturingLogger<ActorRestrictionMiddleware>();
        var request = WithoutConsent(nameof(AnnotationsHttp.SetAnnotation), "PUT", new RecordingWriteConsents());

        var exception = await Should.ThrowAsync<AccessDeniedException>(() => new ActorRestrictionMiddleware(logger).Invoke(request.FunctionContext, _ => Task.CompletedTask));

        exception.ErrorCode.ShouldBe(ErrorCodes.WriteConsentRequired);
        exception.Message.ShouldContain("'acme.web'");
        var entry = logger.Entries.ShouldHaveSingleItem();
        entry.Level.ShouldBe(LogLevel.Warning);
        entry.Message.ShouldBe($"A request SetAnnotation PUT of the account {TestRequests.UserId} via {TestRequests.ActorId} (client {TestRequests.ClientId}) is refused with WriteConsentRequired: the client app may only read (ReadOnlyWithoutConsent)");
    }

    // DeleteKeyValue deletes for good with permanent=true, which no consent covers; the flag is read as its handler reads it.
    [Theory]
    [InlineData("true", false)]
    [InlineData("True", false)]
    [InlineData("false", true)]
    [InlineData("", true)]
    public async Task WithoutConsent_APermanentDeleteOfAKeyValue_IsNotCovered(string permanent, bool isCovered)
    {
        var consents = new RecordingWriteConsents { Consents = { RecordingWriteConsents.Consent() } };
        var request = WithoutConsent(nameof(KeyValuesHttp.DeleteKeyValue), "DELETE", consents);
        request.Query[Definitions.Parameters.Permanent] = permanent;

        (await RefusalAsync(request)).ShouldBe(isCovered ? null : ErrorCodes.WriteConsentNotEnough);

        consents.Calls.Count.ShouldBe(isCovered ? 1 : 0);
    }

    // A consent is for one client app, so a token that names none can neither use nor ask for one.
    [Theory]
    [InlineData(nameof(AnnotationsHttp.SetAnnotation), "PUT")]
    [InlineData(nameof(ViewTransferHttp.StartViewImport), "POST")]
    [InlineData(nameof(WriteConsentsHttp.RequestWriteConsent), "POST")]
    public async Task WithoutConsent_ATokenWithoutAClient_MayOnlyRead(string functionName, string method)
    {
        var consents = new RecordingWriteConsents { Consents = { RecordingWriteConsents.Consent() } };
        var request = OnFunction(TestRequests.DelegatedUser([ActorRestrictions.NoSecretReveal, ActorRestrictions.ReadOnlyWithoutConsent], method), functionName, consents);

        (await RefusalAsync(request)).ShouldBe(ErrorCodes.ActorReadOnly);

        consents.Calls.ShouldBeEmpty();
    }

    // ReadOnly next to it wins, in either order: a token from before the operator allowed consents, or an operator who turned
    // them off. Even the ask is refused, as a consent would do nothing.
    [Theory]
    [InlineData(nameof(AnnotationsHttp.SetAnnotation), "PUT", ActorRestrictions.ReadOnly, ActorRestrictions.ReadOnlyWithoutConsent)]
    [InlineData(nameof(AnnotationsHttp.SetAnnotation), "PUT", ActorRestrictions.ReadOnlyWithoutConsent, ActorRestrictions.ReadOnly)]
    [InlineData(nameof(WriteConsentsHttp.RequestWriteConsent), "POST", ActorRestrictions.ReadOnlyWithoutConsent, ActorRestrictions.ReadOnly)]
    public async Task ReadOnlyNextToWithoutConsent_Wins(string functionName, string method, string first, string second)
    {
        var consents = new RecordingWriteConsents { Consents = { RecordingWriteConsents.Consent() } };
        var request = OnFunction(TestRequests.DelegatedUser([first, second], method, client: TestRequests.ClientId), functionName, consents);

        (await RefusalAsync(request)).ShouldBe(ErrorCodes.ActorReadOnly);

        consents.Calls.ShouldBeEmpty();
    }

    // An error of the storage fails the request; it never lets a write through.
    [Fact]
    public async Task WithoutConsent_AnErrorOfTheStorage_FailsTheRequest()
    {
        var failure = new InvalidOperationException("Cosmos DB is not there.");
        var request = WithoutConsent(nameof(AnnotationsHttp.SetAnnotation), "PUT", new RecordingWriteConsents { Failure = failure });
        var called = false;

        var exception = await Should.ThrowAsync<InvalidOperationException>(() => new ActorRestrictionMiddleware(NullLogger<ActorRestrictionMiddleware>.Instance).Invoke(request.FunctionContext, _ =>
        {
            called = true;
            return Task.CompletedTask;
        }));

        exception.ShouldBeSameAs(failure);
        called.ShouldBeFalse();
    }

    // The limits of a consent (WriteConsentLimits, the secret rights) hold in the scope only, so it must be there for the
    // whole request that passed by one, and for no other: the person and a trusted client app keep their rights.
    [Fact]
    public async Task OnlyAConsentedWrite_RunsInAWriteConsentScope()
    {
        var consents = new RecordingWriteConsents { Consents = { RecordingWriteConsents.Consent() } };
        const string write = nameof(ConfigurationHttp.SetConfiguration);

        (await RunsInScopeAsync(WithoutConsent(write, "PUT", consents))).ShouldBeTrue();
        WriteConsentScope.IsActive.ShouldBeFalse("the scope ends with the request");

        (await RunsInScopeAsync(WithoutConsent(nameof(ConfigurationHttp.GetConfiguration), "GET", consents))).ShouldBeFalse("a read under the same restriction");
        (await RunsInScopeAsync(OnFunction(TestRequests.User("PUT"), write, consents))).ShouldBeFalse("the person");
        (await RunsInScopeAsync(OnFunction(TestRequests.DelegatedUser([ActorRestrictions.NoSecretReveal], "PUT", client: TestRequests.ClientId), write, consents))).ShouldBeFalse("a trusted client app");

        consents.Calls.ShouldHaveSingleItem();
    }

    // The codes are what a client app acts on: it asks for a consent, or it tells the person to make the change.
    [Fact]
    public void TheRefusalsOfAConsent_AreMappedTo403()
    {
        foreach (var (refusal, errorCode) in new[]
        {
            (ActorRestrictionMiddleware.ConsentRequired("acme", "web"), "WriteConsentRequired"),
            (WriteConsentLimits.NotEnough("it writes a secret."), "WriteConsentNotEnough"),
        })
        {
            ErrorResponseMapping.TryMap(refusal, out var status, out var response).ShouldBeTrue();

            status.ShouldBe(HttpStatusCode.Forbidden);
            response!.ErrorCode.ShouldBe(errorCode);
            response.Message.ShouldBe(refusal.Message);
        }
    }

    // A request of the client app of TestRequests under ReadOnlyWithoutConsent and NoSecretReveal.
    private static TestHttpRequestData WithoutConsent(string functionName, string method, RecordingWriteConsents consents)
    {
        var request = TestRequests.DelegatedUser([ActorRestrictions.NoSecretReveal, ActorRestrictions.ReadOnlyWithoutConsent], method, client: TestRequests.ClientId);
        return OnFunction(request, functionName, consents);
    }

    // The request as the worker hands it to the middleware: its function, the route values of the project acme.web, and the
    // services with the write consents.
    private static TestHttpRequestData OnFunction(TestHttpRequestData request, string functionName, RecordingWriteConsents consents)
    {
        var context = (TestFunctionContext)request.FunctionContext;
        context.Definition = new NamedFunctionDefinition(functionName);
        context.BindingData = new Dictionary<string, object?>
        {
            [RouteNames.Organization] = "acme",
            [RouteNames.Project] = "web",
            [RouteNames.View] = "default",
        };
        context.InstanceServices = new ServiceCollection().AddSingleton<IWriteConsentService>(consents).BuildServiceProvider();
        return request;
    }

    // The error code of the refusal, without the function called; null when the request passed.
    private static async Task<string?> RefusalAsync(TestHttpRequestData request)
    {
        var called = false;

        try
        {
            await new ActorRestrictionMiddleware(NullLogger<ActorRestrictionMiddleware>.Instance).Invoke(request.FunctionContext, _ =>
            {
                called = true;
                return Task.CompletedTask;
            });
        }
        catch (AccessDeniedException exception)
        {
            called.ShouldBeFalse();
            return exception.ErrorCode;
        }

        called.ShouldBeTrue();
        return null;
    }

    // Whether the scope is there for the function, also after it awaited something.
    private static async Task<bool> RunsInScopeAsync(TestHttpRequestData request)
    {
        bool? isActive = null;

        await new ActorRestrictionMiddleware(NullLogger<ActorRestrictionMiddleware>.Instance).Invoke(request.FunctionContext, async _ =>
        {
            await Task.Yield();
            isActive = WriteConsentScope.IsActive;
        });

        return isActive.ShouldNotBeNull();
    }
}
