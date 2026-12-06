using System.Reflection;

using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Annotating;
using _42.Platform.Storyteller.Api.Models;
using _42.Platform.Storyteller.Api.Security;
using _42.Platform.Storyteller.Api.V1;
using _42.Platform.Storyteller.Binding;
using _42.Platform.Storyteller.Configuring;
using _42.Platform.Storyteller.KeyValues;

using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;

using Newtonsoft.Json.Linq;

namespace _42.Platform.Storyteller.Api.Functions.UnitTests;

// A machine restricted to one execution, at the handlers: it reaches the execution and its descendants, and gets
// 403 AnnotationRestricted before any service is called for an ancestor, a sibling or an operation that spans the
// project. The machine branch of the access checks runs in every build, so these tests hold in Debug and Release.
// MachineRestrictionHttpTests.Handlers.cs runs every handler of one annotation, the project-wide ones and the rest from
// tables, also against the machine scopes of each handler.
public partial class MachineRestrictionHttpTests
{
    private const string Org = "acme";
    private const string Project = "billing";
    private const string DefaultView = "default";

    // The key of the machine, one of its descendants, and keys outside of it.
    private const string Restriction = "exe.northwind.invoicing.prod";
    private const string Descendant = "uxe.northwind.invoicing.prod.export";
    private const string Parent = "usg.northwind.invoicing";
    private const string Ancestor = "sbt.northwind";
    private const string Sibling = "exe.northwind.invoicing.dev";

    // Why a machine is refused a scope.
    private const string NotStored = "which the machine was not created with";
    private const string NotCarried = "which the credentials of the machine do not carry";

    private static readonly AuditStamp Stamp = AuditStamp.Of(AuditActor.System, DateTimeOffset.UnixEpoch);

    private static readonly MachineScope[] EveryManagementScope = [.. MachineScopes.Management];

    [Theory]
    [InlineData(Ancestor)]
    [InlineData(Parent)]
    [InlineData(Sibling)]
    [InlineData("nope")]
    public async Task GetConfiguration_OutsideTheRestriction_IsRefusedBeforeTheService(string key)
    {
        var http = CreateConfigurationHttp(Untouched<IConfigurationService>(), Restricted());

        await ShouldBeRestrictedAsync(() => http.GetConfiguration(MachineRequest(), Org, Project, DefaultView, key));
    }

    [Theory]
    [InlineData(Ancestor)]
    [InlineData(Sibling)]
    public async Task GetConfigurationResolved_OutsideTheRestriction_IsRefusedBeforeTheService(string key)
    {
        var http = CreateConfigurationHttp(Untouched<IConfigurationService>(), Restricted());

        await ShouldBeRestrictedAsync(() => http.GetConfigurationResolved(MachineRequest(), Org, Project, DefaultView, key));
    }

    [Theory]
    [InlineData(Restriction)]
    [InlineData(Descendant)]
    public async Task GetConfiguration_TheRestrictionOrADescendant_ReachesTheService(string key)
    {
        var (configuration, recorder) = Recording<IConfigurationService>();
        recorder.Returns(nameof(IConfigurationService.GetRawConfigurationAsync), StoredConfiguration(key));

        var result = await CreateConfigurationHttp(configuration, Restricted()).GetConfiguration(MachineRequest(), Org, Project, DefaultView, key);

        result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<Configuration>().AnnotationKey.ShouldBe(key);
        var call = recorder.Calls.ShouldHaveSingleItem();
        call.Method.ShouldBe(nameof(IConfigurationService.GetRawConfigurationAsync));
        call.Arg<FullKey>(0).Annotation.ToString().ShouldBe(key);
    }

    [Fact]
    public async Task GetConfigurationResolved_TheRestriction_ReachesTheService()
    {
        var (configuration, recorder) = Recording<IConfigurationService>();
        recorder.Returns(nameof(IConfigurationService.GetRawConfigurationAsync), StoredConfiguration(Restriction));
        recorder.Returns(nameof(IConfigurationService.HasBindings), true);
        recorder.Returns(nameof(IConfigurationService.ResolveConfigurationAsync), StoredConfiguration(Restriction));

        var result = await CreateConfigurationHttp(configuration, Restricted()).GetConfigurationResolved(MachineRequest(), Org, Project, DefaultView, Restriction);

        // The raw read gives the entity tag; the bindings are resolved from it only when it has some.
        result.ShouldBeOfType<OkObjectResult>();
        recorder.Calls.Select(call => call.Method).ShouldBe(
        [
            nameof(IConfigurationService.GetRawConfigurationAsync),
            nameof(IConfigurationService.HasBindings),
            nameof(IConfigurationService.ResolveConfigurationAsync),
        ]);
        recorder.Calls[0].Arg<FullKey>(0).Annotation.ToString().ShouldBe(Restriction);
        recorder.Calls[2].Arg<FullKey>(0).Annotation.ToString().ShouldBe(Restriction);
    }

    [Fact]
    public async Task GetConfigurations_ByTheRestrictedMachine_IsRefusedBeforeTheService()
    {
        var http = CreateConfigurationHttp(Untouched<IConfigurationService>(), Restricted());

        await ShouldBeRestrictedAsync(() => http.GetConfigurations(MachineRequest(), Org, Project, DefaultView));
    }

    // A machine without a key keeps the whole project, whatever blank value was stored.
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task GetConfigurations_ByAnUnrestrictedMachine_ReachesTheService(string? storedKey)
    {
        var (configuration, recorder) = Recording<IConfigurationService>();
        recorder.Returns(nameof(IConfigurationService.ListConfigurationsAsync), new ConfigurationsResponse { Configurations = [] });

        var result = await CreateConfigurationHttp(configuration, new RoleAccess(AccountRole.Reader, storedKey)).GetConfigurations(MachineRequest(), Org, Project, DefaultView);

        result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<ConfigurationsResponse>();
        recorder.Calls.ShouldHaveSingleItem().Method.ShouldBe(nameof(IConfigurationService.ListConfigurationsAsync));
    }

    // A stored key that does not parse restricts the machine to nothing.
    [Fact]
    public async Task GetConfiguration_ByAMachineWithAnInvalidStoredKey_IsRefusedBeforeTheService()
    {
        var http = CreateConfigurationHttp(Untouched<IConfigurationService>(), new RoleAccess(AccountRole.Reader, "not a key"));

        await ShouldBeRestrictedAsync(() => http.GetConfiguration(MachineRequest(), Org, Project, DefaultView, Restriction));
    }

    [Fact]
    public async Task GetAnnotations_ByTheRestrictedMachine_IsRefusedBeforeTheService()
    {
        var http = CreateAnnotationsHttp(Untouched<IAnnotationService>());

        await ShouldBeRestrictedAsync(() => http.GetAnnotations(MachineRequest(), Org, Project, DefaultView));
    }

    [Theory]
    [InlineData(Ancestor)]
    [InlineData(Sibling)]
    public async Task GetAnnotation_OutsideTheRestriction_IsRefusedBeforeTheService(string key)
    {
        var http = CreateAnnotationsHttp(Untouched<IAnnotationService>());

        await ShouldBeRestrictedAsync(() => http.GetAnnotation(MachineRequest(), Org, Project, DefaultView, key));
    }

    [Fact]
    public async Task GetAnnotation_TheRestriction_ReachesTheService()
    {
        var (annotations, recorder) = Recording<IAnnotationService>();
        recorder.Returns(nameof(IAnnotationService.GetAnnotationWithMarkerAsync), new MarkedRead<Annotation>(StoredAnnotation(Restriction), "\"1\""));

        var result = await CreateAnnotationsHttp(annotations).GetAnnotation(MachineRequest(), Org, Project, DefaultView, Restriction);

        result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<Annotation>().AnnotationKey.ShouldBe(Restriction);
        var call = recorder.Calls.ShouldHaveSingleItem();
        call.Method.ShouldBe(nameof(IAnnotationService.GetAnnotationWithMarkerAsync));
        call.Arg<FullKey>(0).Annotation.ToString().ShouldBe(Restriction);
    }

    [Fact]
    public async Task SetAnnotations_WithOneKeyOutsideTheRestriction_IsRefusedBeforeTheService()
    {
        var http = CreateAnnotationsHttp(Untouched<IAnnotationService>());
        List<Annotation> body = [StoredAnnotation(Restriction), StoredAnnotation(Descendant), StoredAnnotation("cnt.northwind.prod")];

        await ShouldBeRestrictedAsync(() => http.SetAnnotations(MachineRequest("POST", FunctionTestDoubles.ToJsonBody(body)), Org, Project, DefaultView));
    }

    [Fact]
    public async Task SetAnnotations_EveryKeyInTheRestriction_ReachesTheService()
    {
        var (annotations, recorder) = Recording<IAnnotationService>();
        List<Annotation> body = [StoredAnnotation(Restriction), StoredAnnotation(Descendant)];
        recorder.Returns(nameof(IAnnotationService.CreateAnnotationsAsync), body.AsEnumerable());

        var result = await CreateAnnotationsHttp(annotations).SetAnnotations(MachineRequest("POST", FunctionTestDoubles.ToJsonBody(body)), Org, Project, DefaultView);

        result.ShouldBeOfType<OkObjectResult>();
        var call = recorder.Calls.ShouldHaveSingleItem();
        call.Method.ShouldBe(nameof(IAnnotationService.CreateAnnotationsAsync));
        call.Arg<IEnumerable<Annotation>>(1).Select(annotation => annotation.AnnotationKey).ShouldBe([Restriction, Descendant]);
    }

    // The service creates the missing ancestors too; the restricted machine gets back only what it may address.
    [Fact]
    public async Task SetAnnotations_TheRestriction_LeavesTheCreatedAncestorsOutOfTheAnswer()
    {
        var (annotations, recorder) = Recording<IAnnotationService>();
        recorder.Returns(nameof(IAnnotationService.CreateAnnotationsAsync), CreatedWithTheAncestors());
        List<Annotation> body = [StoredAnnotation(Descendant)];

        var result = await CreateAnnotationsHttp(annotations).SetAnnotations(MachineRequest("POST", FunctionTestDoubles.ToJsonBody(body)), Org, Project, DefaultView);

        var created = result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeAssignableTo<IEnumerable<Annotation>>()!;
        created.Select(annotation => annotation.AnnotationKey).ShouldBe([Restriction, Descendant]);
        recorder.Calls.ShouldHaveSingleItem().Method.ShouldBe(nameof(IAnnotationService.CreateAnnotationsAsync));
    }

    [Fact]
    public async Task SetAnnotations_ByAnUnrestrictedMachine_AnswersEveryCreatedAnnotation()
    {
        var (annotations, recorder) = Recording<IAnnotationService>();
        recorder.Returns(nameof(IAnnotationService.CreateAnnotationsAsync), CreatedWithTheAncestors());
        var http = CreateAnnotationsHttp(annotations, new RoleAccess(AccountRole.Contributor, managementScopes: [MachineScope.AnnotationManage]));
        List<Annotation> body = [StoredAnnotation(Descendant)];

        var result = await http.SetAnnotations(MachineRequest("POST", FunctionTestDoubles.ToJsonBody(body)), Org, Project, DefaultView);

        var created = result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeAssignableTo<IEnumerable<Annotation>>()!;
        created.Select(annotation => annotation.AnnotationKey).ShouldBe([Ancestor, Parent, Restriction, Descendant]);
    }

    // Deserialization keeps the last AnnotationKey. An allowed key written first must not authorize the one that is stored.
    [Theory]
    [InlineData("""[{"AnnotationKey":"exe.northwind.invoicing.prod","annotationKey":"sbt.northwind","Name":"northwind","AnnotationType":"Subject","ProjectName":"x","ViewName":"y"}]""")]
    [InlineData("""[{"AnnotationKey":"exe.northwind.invoicing.prod","AnnotationKey":"sbt.northwind","Name":"northwind","AnnotationType":"Subject","ProjectName":"x","ViewName":"y"}]""")]
    public async Task SetAnnotations_WithADuplicateKeyOutsideTheRestriction_IsRefusedBeforeTheService(string body)
    {
        var http = CreateAnnotationsHttp(Untouched<IAnnotationService>());

        await ShouldBeRestrictedAsync(() => http.SetAnnotations(MachineRequest("POST", body), Org, Project, DefaultView));
    }

    [Fact]
    public async Task SetAnnotations_WithADuplicateKeyInsideTheRestriction_StoresTheLastKey()
    {
        var (annotations, recorder) = Recording<IAnnotationService>();
        recorder.Returns(nameof(IAnnotationService.CreateAnnotationsAsync), (IEnumerable<Annotation>)[StoredAnnotation(Restriction)]);
        const string body = """[{"AnnotationKey":"sbt.northwind","annotationKey":"exe.northwind.invoicing.prod","Name":"prod","AnnotationType":"Execution","ProjectName":"x","ViewName":"y"}]""";

        var result = await CreateAnnotationsHttp(annotations).SetAnnotations(MachineRequest("POST", body), Org, Project, DefaultView);

        result.ShouldBeOfType<OkObjectResult>();
        var call = recorder.Calls.ShouldHaveSingleItem();
        call.Method.ShouldBe(nameof(IAnnotationService.CreateAnnotationsAsync));
        call.Arg<IEnumerable<Annotation>>(1).Select(annotation => annotation.AnnotationKey).ShouldBe([Restriction]);
    }

    // The keys of the body are checked before its 400s, so a null entry does not hide a key outside the restriction.
    [Fact]
    public async Task SetAnnotations_WithAKeyOutsideTheRestrictionAndANullEntry_IsRefusedBeforeTheService()
    {
        var http = CreateAnnotationsHttp(Untouched<IAnnotationService>());
        var body = FunctionTestDoubles.ToJsonBody<List<Annotation?>>([StoredAnnotation(Restriction), null, StoredAnnotation(Ancestor)]);

        await ShouldBeRestrictedAsync(() => http.SetAnnotations(MachineRequest("POST", body), Org, Project, DefaultView));
    }

    // A body that names no key passes the restriction and gets the 400 of the body.
    [Theory]
    [InlineData("{", "The request body is not a list of annotations (at $).")]
    [InlineData("", "The annotations are missing.")]
    [InlineData("[null]", "The annotations must not contain null entries.")]
    public async Task SetAnnotations_ByTheRestrictedMachine_WithABodyWithoutKeys_IsBadRequest(string body, string message)
    {
        var http = CreateAnnotationsHttp(Untouched<IAnnotationService>());

        var result = await http.SetAnnotations(MachineRequest("POST", body), Org, Project, DefaultView);

        result.ShouldBeOfType<BadRequestObjectResult>().Value.ShouldBeOfType<ErrorResponse>().Message.ShouldBe(message);
    }

    [Fact]
    public async Task FindDeletedAnnotations_WithAKeyOutsideTheRestriction_IsRefusedBeforeTheService()
    {
        var http = CreateAnnotationsHttp(Untouched<IAnnotationService>());
        var model = new AnnotationKeysRequest { Keys = [Descendant, Sibling] };

        await ShouldBeRestrictedAsync(() => http.FindDeletedAnnotations(MachineRequest("POST", FunctionTestDoubles.ToJsonBody(model)), Org, Project, DefaultView));
    }

    [Fact]
    public async Task FindDeletedAnnotations_TheRestrictionAndADescendant_ReachTheService()
    {
        var (annotations, recorder) = Recording<IAnnotationService>();
        recorder.Returns(nameof(IAnnotationService.FindDeletedAnnotationsAsync), (IReadOnlyList<Annotation>)[StoredAnnotation(Descendant)]);
        var model = new AnnotationKeysRequest { Keys = [Restriction, Descendant] };

        var result = await CreateAnnotationsHttp(annotations).FindDeletedAnnotations(MachineRequest("POST", FunctionTestDoubles.ToJsonBody(model)), Org, Project, DefaultView);

        var deleted = result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeAssignableTo<IReadOnlyList<Annotation>>()!;
        deleted.ShouldHaveSingleItem().AnnotationKey.ShouldBe(Descendant);
        var call = recorder.Calls.ShouldHaveSingleItem();
        call.Method.ShouldBe(nameof(IAnnotationService.FindDeletedAnnotationsAsync));
        call.Args[..3].ShouldBe([Org, Project, DefaultView]);
        call.Arg<IReadOnlyCollection<AnnotationKey>>(3).Select(key => key.ToString()).ShouldBe([Restriction, Descendant]);
    }

    [Fact]
    public async Task RestoreAnnotations_WithAKeyOutsideTheRestriction_IsRefusedBeforeTheService()
    {
        var http = CreateAnnotationsHttp(Untouched<IAnnotationService>());
        var model = new AnnotationRestoreRequest { Keys = [Restriction, Ancestor] };

        await ShouldBeRestrictedAsync(() => http.RestoreAnnotations(MachineRequest("POST", FunctionTestDoubles.ToJsonBody(model)), Org, Project, DefaultView));
    }

    // The service restores the deleted ancestors too; the restricted machine gets back only what it may address.
    [Fact]
    public async Task RestoreAnnotations_TheRestriction_LeavesTheRestoredAncestorsOutOfTheAnswer()
    {
        var (annotations, recorder) = Recording<IAnnotationService>();
        recorder.Returns(nameof(IAnnotationService.RestoreAnnotationsAsync), new AnnotationRestoreResult
        {
            Annotations = [StoredAnnotation(Ancestor), StoredAnnotation(Parent), StoredAnnotation(Restriction), StoredAnnotation(Descendant)],
            CreatedKeys = ["cnt.northwind.prod", Descendant],
        });
        var model = new AnnotationRestoreRequest { Keys = [Restriction] };

        var result = await CreateAnnotationsHttp(annotations).RestoreAnnotations(MachineRequest("POST", FunctionTestDoubles.ToJsonBody(model)), Org, Project, DefaultView);

        var restored = result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<AnnotationRestoreResult>();
        restored.Annotations.Select(annotation => annotation.AnnotationKey).ShouldBe([Restriction, Descendant]);
        restored.CreatedKeys.ShouldBe([Descendant]);
    }

    [Fact]
    public async Task RestoreAnnotations_ByAnUnrestrictedMachine_AnswersEveryRestoredAnnotation()
    {
        var (annotations, recorder) = Recording<IAnnotationService>();
        recorder.Returns(nameof(IAnnotationService.RestoreAnnotationsAsync), new AnnotationRestoreResult
        {
            Annotations = [StoredAnnotation(Ancestor), StoredAnnotation(Restriction)],
            CreatedKeys = [Ancestor],
        });
        var http = CreateAnnotationsHttp(annotations, new RoleAccess(AccountRole.Contributor, managementScopes: [MachineScope.AnnotationManage]));
        var model = new AnnotationRestoreRequest { Keys = [Restriction] };

        var result = await http.RestoreAnnotations(MachineRequest("POST", FunctionTestDoubles.ToJsonBody(model)), Org, Project, DefaultView);

        var restored = result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<AnnotationRestoreResult>();
        restored.Annotations.Select(annotation => annotation.AnnotationKey).ShouldBe([Ancestor, Restriction]);
        restored.CreatedKeys.ShouldBe([Ancestor]);
    }

    // The bulk create and restore need Annotation.Manage from a machine (424-57), checked after the restriction: a key
    // outside of it is AnnotationRestricted first, and a body inside of it is AccessDenied, before the service.
    [Fact]
    public async Task Bulk_ByTheRestrictedMachineWithoutAnnotationManage_IsRestrictedFirst()
    {
        var http = CreateAnnotationsHttp(Untouched<IAnnotationService>(), RestrictedWithoutManagementScopes());
        List<Annotation> created = [StoredAnnotation(Restriction), StoredAnnotation(Ancestor)];
        var restored = new AnnotationRestoreRequest { Keys = [Restriction, Ancestor] };

        await ShouldBeRestrictedAsync(() => http.SetAnnotations(MachineRequest("POST", FunctionTestDoubles.ToJsonBody(created)), Org, Project, DefaultView));
        await ShouldBeRestrictedAsync(() => http.RestoreAnnotations(MachineRequest("POST", FunctionTestDoubles.ToJsonBody(restored)), Org, Project, DefaultView));
    }

    [Fact]
    public async Task Bulk_InsideTheRestrictionWithoutAnnotationManage_IsAccessDeniedBeforeTheService()
    {
        var http = CreateAnnotationsHttp(Untouched<IAnnotationService>(), RestrictedWithoutManagementScopes());
        List<Annotation> created = [StoredAnnotation(Restriction), StoredAnnotation(Descendant)];
        var restored = new AnnotationRestoreRequest { Keys = [Restriction, Descendant] };

        await ShouldNeedTheScopeAsync(() => http.SetAnnotations(MachineRequest("POST", FunctionTestDoubles.ToJsonBody(created)), Org, Project, DefaultView), MachineScope.AnnotationManage);
        await ShouldNeedTheScopeAsync(() => http.RestoreAnnotations(MachineRequest("POST", FunctionTestDoubles.ToJsonBody(restored)), Org, Project, DefaultView), MachineScope.AnnotationManage);
    }

    // The bulk handlers read the body before the access check, but a machine without the runtime scope of the
    // operation gets its 403 before the 400 of a body that cannot be read.
    [Fact]
    public async Task Bulk_WithABodyThatCannotBeRead_ByAMachineWithoutTheRuntimeScope_IsAccessDeniedFirst()
    {
        var http = CreateAnnotationsHttp(Untouched<IAnnotationService>(), new RoleAccess(AccountRole.None, scopes: [MachineScope.ConfigurationRead, MachineScope.AnnotationManage]));

        await ShouldNeedTheScopeAsync(() => http.SetAnnotations(MachineRequest("POST", "{"), Org, Project, DefaultView), MachineScope.AnnotationWrite);
        await ShouldNeedTheScopeAsync(() => http.FindDeletedAnnotations(MachineRequest("POST", "{"), Org, Project, DefaultView), MachineScope.AnnotationRead);
        await ShouldNeedTheScopeAsync(() => http.RestoreAnnotations(MachineRequest("POST", "{"), Org, Project, DefaultView), MachineScope.AnnotationWrite);
    }

    // A body that cannot be read names no key, so it passes the restriction and gets the 400 of the body.
    [Fact]
    public async Task DeletedAnnotations_ByTheRestrictedMachine_WithABodyThatCannotBeRead_AreBadRequest()
    {
        var http = CreateAnnotationsHttp(Untouched<IAnnotationService>());

        var lookup = await http.FindDeletedAnnotations(MachineRequest("POST", "{"), Org, Project, DefaultView);
        var restore = await http.RestoreAnnotations(MachineRequest("POST", "{"), Org, Project, DefaultView);

        lookup.ShouldBeOfType<BadRequestObjectResult>().Value.ShouldBeOfType<ErrorResponse>().ErrorCode.ShouldBe(ErrorCodes.InvalidKey);
        restore.ShouldBeOfType<BadRequestObjectResult>().Value.ShouldBeOfType<ErrorResponse>().ErrorCode.ShouldBe(ErrorCodes.InvalidKey);
    }

    [Fact]
    public async Task GetConfigurationSchema_OfAType_IsRefusedBeforeTheService()
    {
        var http = CreateSchemaHttp(Untouched<IConfigurationSchemaService>());

        await ShouldBeRestrictedAsync(() => http.GetConfigurationSchema(MachineRequest(), Org, Project, DefaultView, "exe"));
    }

    [Fact]
    public async Task GetAnnotationSchema_OfAnAncestor_IsRefusedBeforeTheService()
    {
        var http = CreateSchemaHttp(Untouched<IConfigurationSchemaService>());

        await ShouldBeRestrictedAsync(() => http.GetAnnotationSchema(MachineRequest(), Org, Project, DefaultView, Ancestor));
    }

    [Fact]
    public async Task GetAnnotationSchema_TheRestriction_ReachesTheSchemaService()
    {
        var (schemas, recorder) = Recording<IConfigurationSchemaService>();
        recorder.Returns(nameof(IConfigurationSchemaService.GetAnnotationSchemaAsync), new ConfigurationSchema
        {
            View = DefaultView,
            AnnotationKey = Restriction,
            Version = 1,
            Content = new JObject(),
            Modified = Stamp,
        });

        var result = await CreateSchemaHttp(schemas).GetAnnotationSchema(MachineRequest(), Org, Project, DefaultView, Restriction);

        result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<ConfigurationSchema>().AnnotationKey.ShouldBe(Restriction);
        var call = recorder.Calls.ShouldHaveSingleItem();
        call.Method.ShouldBe(nameof(IConfigurationSchemaService.GetAnnotationSchemaAsync));
        call.Args.ShouldBe([Org, Project, DefaultView, Restriction]);
    }

    [Fact]
    public async Task GetKeyValues_ByTheRestrictedMachine_IsRefusedBeforeTheService()
    {
        var http = new KeyValuesHttp(Untouched<IKeyValueService>(), Restricted(), new FixedKeyValuePolicies(), FunctionTestDoubles.ApiJsonOptions, NullLogger<KeyValuesHttp>.Instance);

        await ShouldBeRestrictedAsync(() => http.GetKeyValues(MachineRequest(), Org, Project, DefaultView));
    }

    // The views and the binding catalog hold no annotation data.
    [Fact]
    public async Task GetViews_WithoutDiscovery_ReachesTheViewService()
    {
        var (views, recorder) = Recording<IViewService>();
        recorder.Returns(nameof(IViewService.GetViewsAsync), (IReadOnlyList<View>)[new View { Name = DefaultView, IsDefault = true }]);

        var result = await new ViewsHttp(views, Restricted(), FunctionTestDoubles.ApiJsonOptions).GetViews(MachineRequest(), Org, Project, discover: false);

        result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeAssignableTo<IReadOnlyList<View>>()!.ShouldHaveSingleItem().Name.ShouldBe(DefaultView);
        var call = recorder.Calls.ShouldHaveSingleItem();
        call.Method.ShouldBe(nameof(IViewService.GetViewsAsync));
        call.Args.ShouldBe([Org, Project, false, false]);
    }

    [Fact]
    public async Task GetBindingCatalog_ReachesTheCatalog()
    {
        var (catalog, recorder) = Recording<IBindingCatalog>();
        recorder.Returns(nameof(IBindingCatalog.GetCatalog), new BindingCatalog());

        var result = await new BindingsHttp(Restricted(), catalog).GetBindingCatalog(MachineRequest(), Org, Project);

        result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<BindingCatalog>();
        recorder.Calls.ShouldHaveSingleItem().Method.ShouldBe(nameof(IBindingCatalog.GetCatalog));
    }

    private static async Task ShouldBeRestrictedAsync(Func<Task> act)
    {
        var exception = await Should.ThrowAsync<AccessDeniedException>(act);
        exception.ErrorCode.ShouldBe(ErrorCodes.AnnotationRestricted);
    }

    // A scope of the operation that the machine document lacks (NotStored) or its credentials do (NotCarried).
    private static async Task ShouldNeedTheScopeAsync(Func<Task> act, MachineScope scope, string reason = NotStored)
    {
        var exception = await Should.ThrowAsync<AccessDeniedException>(act);
        exception.ErrorCode.ShouldBe(ErrorCodes.AccessDenied);
        exception.Message.ShouldBe($"This operation needs the scope {MachineScopes.ToScopeString(scope)}, {reason}.");
    }

    // The credentials carry every scope; the restriction and the scopes the machine has come from the machine document.
    // A body goes as JSON, with its content type.
    private static TestHttpRequestData MachineRequest(string method = "GET", string? body = null)
    {
        return TestRequests.Machine(method: method, body: body);
    }

    // The restricted machine has every management scope, so the tests of the restriction keep testing the restriction
    // alone; the management operations refuse the same machine without them (RestrictedWithoutManagementScopes).
    private static RoleAccess Restricted()
    {
        return new RoleAccess(AccountRole.Reader, Restriction, EveryManagementScope);
    }

    private static RoleAccess RestrictedWithoutManagementScopes()
    {
        return new RoleAccess(AccountRole.Reader, Restriction);
    }

    private static ConfigurationHttp CreateConfigurationHttp(IConfigurationService configuration, IAccessService access)
    {
        return new ConfigurationHttp(
            configuration,
            Untouched<IAnnotationService>(),
            access,
            new FixedKeyValuePolicies(requireMtls: false),
            NullLogger<ConfigurationHttp>.Instance);
    }

    private static AnnotationsHttp CreateAnnotationsHttp(IAnnotationService annotations, IAccessService? access = null)
    {
        return new AnnotationsHttp(annotations, access ?? Restricted(), TimeProvider.System, FunctionTestDoubles.ApiJsonOptions, NullLogger<AnnotationsHttp>.Instance);
    }

    private static ConfigurationSchemaHttp CreateSchemaHttp(IConfigurationSchemaService schemas)
    {
        return new ConfigurationSchemaHttp(schemas, Restricted(), NullLogger<ConfigurationSchemaHttp>.Instance);
    }

    private static Configuration StoredConfiguration(string key)
    {
        return new Configuration { AnnotationKey = key, Version = 1, Content = new JObject(), Modified = Stamp };
    }

    private static Annotation StoredAnnotation(string key)
    {
        var annotationKey = AnnotationKey.Parse(key);
        return new Annotation
        {
            ProjectName = Project,
            ViewName = DefaultView,
            AnnotationKey = key,
            Name = annotationKey.Name,
            AnnotationType = annotationKey.Type,
            Created = Stamp,
            Modified = Stamp,
        };
    }

    // What a create below the restriction answers when the ancestors were missing: they come first.
    private static List<Annotation> CreatedWithTheAncestors()
    {
        return [StoredAnnotation(Ancestor), StoredAnnotation(Parent), StoredAnnotation(Restriction), StoredAnnotation(Descendant)];
    }

    // The machine must be refused before the service is reached.
    private static T Untouched<T>()
        where T : class
    {
        return DispatchProxy.Create<T, UntouchedProxy>();
    }

    private static (T Service, RecordingProxy Recorder) Recording<T>()
        where T : class
    {
        var service = DispatchProxy.Create<T, RecordingProxy>();
        return (service, (RecordingProxy)(object)service);
    }

    public sealed record RecordedCall(string Method, object?[] Args)
    {
        public T Arg<T>(int index) => (T)Args[index]!;
    }

    public class UntouchedProxy : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            throw new InvalidOperationException($"{targetMethod?.Name} must not be called.");
        }
    }

    // Records every call and answers with the result given for the method, or with null; also with null for an
    // overload of the name whose return type the result does not fit.
    public class RecordingProxy : DispatchProxy
    {
        private readonly Dictionary<string, object?> _results = [];

        public List<RecordedCall> Calls { get; } = [];

        public void Returns(string method, object? result)
        {
            _results[method] = result;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            var method = targetMethod ?? throw new ArgumentNullException(nameof(targetMethod));
            Calls.Add(new RecordedCall(method.Name, args ?? []));
            _results.TryGetValue(method.Name, out var result);
            return Completed(method.ReturnType, result);
        }

        private static object? Completed(Type returnType, object? result)
        {
            if (returnType == typeof(Task))
            {
                return Task.CompletedTask;
            }

            if (returnType.IsGenericType && returnType.GetGenericTypeDefinition() == typeof(Task<>))
            {
                var resultType = returnType.GetGenericArguments()[0];
                return typeof(Task)
                    .GetMethod(nameof(Task.FromResult))!
                    .MakeGenericMethod(resultType)
                    .Invoke(null, [resultType.IsInstanceOfType(result) ? result : null]);
            }

            return result;
        }
    }
}
