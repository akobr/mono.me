using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;

using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Api.Models;
using _42.Platform.Storyteller.Api.OpenApi;
using _42.Platform.Storyteller.Api.OpenApi.Filters;
using _42.Platform.Storyteller.Api.Security;
using _42.Platform.Storyteller.Api.V1;
using _42.Platform.Storyteller.Clients;

using Microsoft.AspNetCore.Http;
using Microsoft.Azure.Functions.Worker.Extensions.OpenApi;
using Microsoft.Azure.WebJobs.Extensions.OpenApi.Core.Abstractions;
using Microsoft.Azure.WebJobs.Extensions.OpenApi.Core.Attributes;
using Microsoft.Azure.WebJobs.Extensions.OpenApi.Core.Configurations;
using Microsoft.OpenApi;

using ApiOpenApiOptions = _42.Platform.Storyteller.Api.OpenApi.OpenApiConfigurationOptions;

namespace _42.Platform.Storyteller.Api.Functions.UnitTests;

// Renders the OpenAPI document the way the Functions host does (the same engine, options and filters), so the SDKs can be
// regenerated without a running host: set STORYTELLER_OPENAPI_EXPORT to a file path and the rendered document is written there.
public class OpenApiExportTests
{
    public const string ExportVariable = "STORYTELLER_OPENAPI_EXPORT";

    // The API assembly to render; by default the one in the API project's own output directory.
    public const string AssemblyVariable = "STORYTELLER_OPENAPI_ASSEMBLY";

    // Spec 7.4: the routes that refuse machines whatever their credentials carry.
    private static readonly string[] UserOnlyOperations =
    [
        Definitions.RouteIds.Access.GetAccount,
        Definitions.RouteIds.Access.CreateAccount,
        Definitions.RouteIds.Access.GetAgreements,
        Definitions.RouteIds.Access.AcceptAgreements,
        Definitions.RouteIds.Access.GetAccessPoints,
        Definitions.RouteIds.Access.GetAccessPoint,
        Definitions.RouteIds.Access.UpdateAccessPoint,
        Definitions.RouteIds.Access.SetOrganizationType,
        Definitions.RouteIds.Access.GetOrganizationFeatures,
        Definitions.RouteIds.Access.GetProjects,
        Definitions.RouteIds.Access.SetProjectSettings,
        Definitions.RouteIds.Access.PatchProjectSettings,
        Definitions.RouteIds.Access.CreateAccessPoint,
        Definitions.RouteIds.Access.GrantUserAccess,
        Definitions.RouteIds.Access.RevokeUserAccess,
        Definitions.RouteIds.Access.GetMembers,
        Definitions.RouteIds.Access.SetMemberRole,
        Definitions.RouteIds.Access.RemoveMember,
        Definitions.RouteIds.Access.GetAccessAudit,
        Definitions.RouteIds.Access.GetAccessPointDeletionPreview,
        Definitions.RouteIds.Access.DeleteAccessPoint,
        Definitions.RouteIds.Access.GetAccessPointDeletion,
        Definitions.RouteIds.Access.GetDeletions,
        Definitions.RouteIds.Access.RestoreAccessPoint,
        Definitions.RouteIds.Access.PurgeAccessPoint,
        Definitions.RouteIds.Access.RequestWriteConsent,
        Definitions.RouteIds.Access.GetWriteConsents,
        Definitions.RouteIds.Access.RevokeWriteConsent,
        Definitions.RouteIds.Access.FindWriteConsentRequest,
        Definitions.RouteIds.Access.ApproveWriteConsent,
        Definitions.RouteIds.Access.GetInvitations,
        Definitions.RouteIds.Access.CreateInvitation,
        Definitions.RouteIds.Access.ResendInvitation,
        Definitions.RouteIds.Access.RevokeInvitation,
        Definitions.RouteIds.Access.GetMyInvitations,
        Definitions.RouteIds.Access.AcceptInvitation,
        Definitions.RouteIds.Access.DeclineInvitation,
        Definitions.RouteIds.Access.GetExhibition,
        Definitions.RouteIds.Access.JoinExhibition,
        Definitions.RouteIds.Access.GetMachineAccesses,
        Definitions.RouteIds.Access.GetMachineAccess,
        Definitions.RouteIds.Access.CreateMachineAccess,
        Definitions.RouteIds.Access.ResetMachineAccess,
        Definitions.RouteIds.Access.DeleteMachineAccess,
        Definitions.RouteIds.Access.GetMachineAuthentication,
        Definitions.RouteIds.Access.SetMachineAuthentication,
        Definitions.RouteIds.Access.GetSharedCertificates,
        Definitions.RouteIds.Access.IssueSharedCertificate,
        Definitions.RouteIds.Access.RevokeSharedCertificate,
        Definitions.RouteIds.Access.GetFederatedIssuers,
        Definitions.RouteIds.Access.GetFederatedIssuer,
        Definitions.RouteIds.Access.SetFederatedIssuer,
        Definitions.RouteIds.Access.DeleteFederatedIssuer,
        Definitions.RouteIds.Access.SetMachineFederationRules,
        Definitions.RouteIds.Annotations.PurgeAnnotation,
        Definitions.RouteIds.Views.CreateView,
        Definitions.RouteIds.Views.UpdateView,
        Definitions.RouteIds.Views.GetViewDeletionPreview,
        Definitions.RouteIds.Views.DeleteView,
        Definitions.RouteIds.Views.GetViewDeletion,
        Definitions.RouteIds.Views.RestoreView,
        Definitions.RouteIds.Views.PurgeView,
        Definitions.RouteIds.KeyValues.PurgeKeyValues,
        Definitions.RouteIds.KeyValues.SetKeyValuePolicy,
        Definitions.RouteIds.KeyValues.GetByokSetup,
        Definitions.RouteIds.KeyValues.VerifyByok,
        Definitions.RouteIds.KeyValues.RotateKeyValueKey,
        Definitions.RouteIds.KeyValues.AddRecipient,
        Definitions.RouteIds.KeyValues.UpdateRecipient,
        Definitions.RouteIds.KeyValues.RemoveRecipient,
        Definitions.RouteIds.KeyValues.GetKeyValueAudit,
        Definitions.RouteIds.KeyValues.GetKeyValueUsage,
    ];

    // Without a bearer token: the token exchanges, the discovery of the Storyteller issuer, the public CA certificate,
    // the sign-in configuration and the build of the running API are anonymous, and a machine renews its certificate with
    // the certificate itself.
    private static readonly string[] AnonymousOperations =
    [
        Definitions.RouteIds.Access.ExchangeMachineToken,
        Definitions.RouteIds.Access.ExchangeUserToken,
        Definitions.RouteIds.Access.GetAuthorizationServerMetadata,
        Definitions.RouteIds.Access.GetJsonWebKeySet,
        Definitions.RouteIds.Access.GetCertificateAuthority,
        Definitions.RouteIds.Access.GetAuthConfiguration,
        Definitions.RouteIds.Access.RenewMachineCertificate,
        Definitions.RouteIds.Health.GetBuild,
    ];

    // The internal routes (Definitions.Routes.Internal) belong to the platform's own clients, not to the public API.
    [Fact]
    public async Task Document_HasNoInternalRoute()
    {
        var json = await RenderAsync();
        using var document = JsonDocument.Parse(json);

        document.RootElement.GetProperty("paths").EnumerateObject().Select(path => path.Name)
            .ShouldNotContain(path => path.Contains("internal", StringComparison.OrdinalIgnoreCase));
        json.ShouldNotContain(nameof(InternalClientsHttp.GetClientsConfiguration));
        json.ShouldNotContain(ClientsContract.KeyHeader);
    }

    [Fact]
    public async Task Document_HasEveryKeyValueOperation_UnderTheKeyValuesTag()
    {
        var json = await RenderAsync();
        using var document = JsonDocument.Parse(json);

        var operations = document.RootElement.GetProperty("paths").EnumerateObject()
            .SelectMany(path => path.Value.EnumerateObject())
            .Select(operation => operation.Value)
            .ToList();
        var keyValueOperations = operations
            .Where(operation => operation.GetProperty("tags").EnumerateArray().Any(tag => tag.GetString() == Definitions.Tags.KeyValues))
            .Select(operation => operation.GetProperty("operationId").GetString())
            .ToList();
        var expected = typeof(Definitions.RouteIds.KeyValues)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Select(field => (string)field.GetValue(null)!)
            .ToList();

        keyValueOperations.ShouldBe(expected, ignoreOrder: true);
        document.RootElement.GetProperty("components").GetProperty("schemas").TryGetProperty("KeyValuePolicy", out _).ShouldBeTrue();
        document.RootElement.GetProperty("info").GetProperty("version").GetString().ShouldMatch(@"^\d+\.\d+\.\d+\.\d+$", "the file version of the API assembly, which names the exported document");
        document.RootElement.GetProperty("servers")[0].GetProperty("url").GetString().ShouldBe("http://localhost:7071/api");

        var exportPath = Environment.GetEnvironmentVariable(ExportVariable);

        if (!string.IsNullOrWhiteSpace(exportPath))
        {
            await File.WriteAllTextAsync(exportPath, json);
        }
    }

    [Fact]
    public async Task Document_DiffOperations_OfferUnifiedText()
    {
        var json = await RenderAsync();
        using var document = JsonDocument.Parse(json);

        var diff = document.RootElement.GetProperty("paths").EnumerateObject()
            .SelectMany(path => path.Value.EnumerateObject())
            .Select(operation => operation.Value)
            .Single(operation => operation.GetProperty("operationId").GetString() == Definitions.RouteIds.KeyValues.GetKeyValueVersionDiff);

        diff.GetProperty("responses").GetProperty("200").GetProperty("content").TryGetProperty("text/plain", out _).ShouldBeTrue();
    }

    // The export and import of a view: five operations below the view, the include filter as a comma-separated list of
    // kinds, and no route of the first spec below configurations/.
    [Fact]
    public async Task Document_HasTheViewTransferOperations_UnderTheTransfersTag()
    {
        var json = await RenderAsync();
        using var document = JsonDocument.Parse(json);

        var paths = document.RootElement.GetProperty("paths").EnumerateObject().ToList();
        var operations = paths
            .SelectMany(path => path.Value.EnumerateObject().Select(operation => (Path: path.Name, Method: operation.Name, Operation: operation.Value)))
            .Where(operation => operation.Operation.GetProperty("tags").EnumerateArray().Any(tag => tag.GetString() == Definitions.Tags.Transfers))
            .ToList();

        operations.Select(operation => $"{operation.Method.ToUpperInvariant()} {operation.Path} {operation.Operation.GetProperty("operationId").GetString()}").ShouldBe(
            [
                "POST /v1/{organization}/{project}/{view}/exports StartViewExport",
                "GET /v1/{organization}/{project}/{view}/exports/{id} GetViewExport",
                "GET /v1/{organization}/{project}/{view}/exports/{id}/archive GetViewExportArchive",
                "POST /v1/{organization}/{project}/{view}/imports StartViewImport",
                "GET /v1/{organization}/{project}/{view}/imports/{id} GetViewImport",
            ],
            ignoreOrder: true);
        paths.Select(path => path.Name).ShouldNotContain(path => path.Contains("/configurations/exports", StringComparison.Ordinal) || path.Contains("/configurations/imports", StringComparison.Ordinal));
        operations.Where(operation => !operation.Operation.GetProperty("responses").TryGetProperty("403", out _)).ShouldBeEmpty("every operation documents its 403");

        var import = operations.Single(operation => operation.Path.EndsWith("/imports", StringComparison.Ordinal)).Operation;
        var parameters = import.GetProperty("parameters").EnumerateArray()
            .Where(parameter => parameter.GetProperty("in").GetString() == "query")
            .ToDictionary(parameter => parameter.GetProperty("name").GetString()!);
        parameters.Keys.ShouldBe(["include", "existing", "force", "dryRun", "fileName"], ignoreOrder: true);

        var include = parameters["include"];
        include.GetProperty("style").GetString().ShouldBe("form");
        include.GetProperty("explode").GetBoolean().ShouldBeFalse("comma-separated");
        include.GetProperty("schema").GetProperty("type").GetString().ShouldBe("array");
        include.GetProperty("schema").GetProperty("items").GetProperty("$ref").GetString().ShouldBe("#/components/schemas/ViewArchiveContent");
        parameters["existing"].GetProperty("schema").GetProperty("$ref").GetString().ShouldBe("#/components/schemas/ViewImportExisting");

        // the kinds and the existing option are shared schemas, so both SDKs have one type for each
        var schemas = document.RootElement.GetProperty("components").GetProperty("schemas");
        var content = schemas.GetProperty("ViewArchiveContent");
        content.GetProperty("enum").EnumerateArray().Select(kind => kind.GetString()).ShouldBe(["Annotations", "Schemas", "Templates", "Configurations"]);
        content.TryGetProperty("default", out _).ShouldBeFalse("no include means all four kinds, not the first");
        var existing = schemas.GetProperty("ViewImportExisting");
        existing.GetProperty("enum").EnumerateArray().Select(value => value.GetString()).ShouldBe(["Overwrite", "Skip"]);
        existing.GetProperty("default").GetString().ShouldBe("Overwrite");

        foreach (var name in new[] { "ViewExportCreate", "ViewExport", "ViewImport" })
        {
            schemas.GetProperty(name).GetProperty("properties").GetProperty("Include").GetProperty("items").GetProperty("$ref").GetString()
                .ShouldBe("#/components/schemas/ViewArchiveContent", name);
        }

        schemas.GetProperty("ViewImport").GetProperty("properties").GetProperty("Existing").GetProperty("$ref").GetString()
            .ShouldBe("#/components/schemas/ViewImportExisting");
    }

    // The token endpoint speaks OAuth: a form body and snake_case JSON, named the same in the document and on the wire.
    [Fact]
    public async Task Document_TokenExchange_UsesTheOAuthFormAndSnakeCaseModels()
    {
        var json = await RenderAsync();
        using var document = JsonDocument.Parse(json);
        var schemas = document.RootElement.GetProperty("components").GetProperty("schemas");

        PropertyNames(schemas, "MachineTokenRequest").ShouldBe(
            ["grant_type", "subject_token", "subject_token_type", "client_id", "audience", "resource", "scope", "requested_token_type"],
            ignoreOrder: true);
        RequiredNames(schemas, "MachineTokenRequest").ShouldBe(["grant_type", "subject_token", "subject_token_type", "client_id"], ignoreOrder: true);
        PropertyNames(schemas, "MachineTokenResponse").ShouldBe(["access_token", "issued_token_type", "token_type", "expires_in", "scope"], ignoreOrder: true);
        PropertyNames(schemas, "OAuthErrorResponse").ShouldBe(["error", "error_description"], ignoreOrder: true);

        var exchange = Operation(document, Definitions.RouteIds.Access.ExchangeMachineToken);
        exchange.GetProperty("requestBody").GetProperty("content").EnumerateObject().Select(content => content.Name)
            .ShouldBe([Definitions.ContentTypes.FormUrlEncoded]);
        exchange.GetProperty("responses").GetProperty("400").GetProperty("content").GetProperty(Definitions.ContentTypes.Json)
            .GetProperty("schema").GetProperty("$ref").GetString().ShouldBe("#/components/schemas/OAuthErrorResponse");
        exchange.GetProperty("responses").TryGetProperty("503", out _).ShouldBeTrue();

        // Anonymous: no security requirement and no 403; the management operations have both.
        (exchange.TryGetProperty("security", out var security) && security.GetArrayLength() > 0).ShouldBeFalse();
        exchange.GetProperty("responses").TryGetProperty("403", out _).ShouldBeFalse();

        foreach (var routeId in new[]
                 {
                     Definitions.RouteIds.Access.GetFederatedIssuers,
                     Definitions.RouteIds.Access.GetFederatedIssuer,
                     Definitions.RouteIds.Access.SetFederatedIssuer,
                     Definitions.RouteIds.Access.DeleteFederatedIssuer,
                     Definitions.RouteIds.Access.SetMachineFederationRules,
                 })
        {
            var operation = Operation(document, routeId);
            operation.GetProperty("tags").EnumerateArray().Select(tag => tag.GetString()).ShouldBe([Definitions.Tags.Access]);
            operation.GetProperty("security").GetArrayLength().ShouldBeGreaterThan(0);
            operation.GetProperty("responses").TryGetProperty("403", out _).ShouldBeTrue();
        }

        // Both PUTs can answer 409 (a re-created issuer name in use, a machine changed concurrently), so the SDKs model it.
        foreach (var routeId in new[] { Definitions.RouteIds.Access.SetFederatedIssuer, Definitions.RouteIds.Access.SetMachineFederationRules })
        {
            Operation(document, routeId).GetProperty("responses").GetProperty("409").GetProperty("content").GetProperty(Definitions.ContentTypes.Json)
                .GetProperty("schema").GetProperty("$ref").GetString().ShouldBe("#/components/schemas/ErrorResponse");
        }

        PropertyNames(schemas, "FederatedIssuer").ShouldContain("RequiredClaims");
        PropertyNames(schemas, "MachineAccess").ShouldContain("FederationRules");
    }

    // The user token exchange speaks OAuth like the machine one: a form of string members only, which the generated C#
    // client sends through a string dictionary, and snake_case JSON that names the actor's restrictions.
    [Fact]
    public async Task Document_UserTokenExchange_UsesTheOAuthFormAndSnakeCaseModels()
    {
        var json = await RenderAsync();
        using var document = JsonDocument.Parse(json);
        var schemas = document.RootElement.GetProperty("components").GetProperty("schemas");

        PropertyNames(schemas, "UserTokenRequest").ShouldBe(
            [
                "grant_type",
                "subject_token",
                "subject_token_type",
                "actor_token",
                "actor_token_type",
                "client_assertion",
                "client_assertion_type",
                "client_id",
                "client_secret",
                "audience",
                "resource",
                "scope",
                "requested_token_type",
            ],
            ignoreOrder: true);
        RequiredNames(schemas, "UserTokenRequest").ShouldBe(["grant_type", "subject_token", "subject_token_type", "client_id"], ignoreOrder: true);
        schemas.GetProperty("UserTokenRequest").GetProperty("properties").EnumerateObject()
            .Where(property => property.Value.GetProperty("type").GetString() != "string")
            .Select(property => property.Name)
            .ShouldBeEmpty("every form member is a string");
        PropertyNames(schemas, "UserTokenResponse").ShouldBe(["access_token", "issued_token_type", "token_type", "expires_in", "scope", "restrictions"], ignoreOrder: true);
        RequiredNames(schemas, "UserTokenResponse").ShouldBe(["access_token", "issued_token_type", "token_type", "expires_in", "scope", "restrictions"], ignoreOrder: true);
        var restrictions = schemas.GetProperty("UserTokenResponse").GetProperty("properties").GetProperty("restrictions");
        restrictions.GetProperty("type").GetString().ShouldBe("array");
        restrictions.GetProperty("items").GetProperty("type").GetString().ShouldBe("string");

        var (path, method, exchange) = PathOperation(document, Definitions.RouteIds.Access.ExchangeUserToken);
        $"{method.ToUpperInvariant()} {path}".ShouldBe("POST /v1/access/token");
        exchange.GetProperty("tags").EnumerateArray().Select(tag => tag.GetString()).ShouldBe([Definitions.Tags.Access]);
        var body = exchange.GetProperty("requestBody").GetProperty("content");
        body.EnumerateObject().Select(content => content.Name).ShouldBe([Definitions.ContentTypes.FormUrlEncoded]);
        body.GetProperty(Definitions.ContentTypes.FormUrlEncoded).GetProperty("schema").GetProperty("$ref").GetString().ShouldBe("#/components/schemas/UserTokenRequest");
        Reference(exchange, "200").ShouldBe("#/components/schemas/UserTokenResponse");
        Reference(exchange, "400").ShouldBe("#/components/schemas/OAuthErrorResponse");
        Reference(exchange, "503").ShouldBe("#/components/schemas/OAuthErrorResponse");

        // Anonymous: no security requirement and no 403.
        (exchange.TryGetProperty("security", out var security) && security.GetArrayLength() > 0).ShouldBeFalse();
        exchange.GetProperty("responses").TryGetProperty("403", out _).ShouldBeFalse();

        // The machine exchange keeps its own models.
        PropertyNames(schemas, "MachineTokenResponse").ShouldNotContain("restrictions");
    }

    // The discovery of the Storyteller issuer under the API base: anonymous, in RFC names. The JWK is a model of its own,
    // so the RsaJsonWebKey of client encryption keeps its names.
    [Fact]
    public async Task Document_Discovery_PublishesTheMetadataAndTheJwksUnderTheApiBase()
    {
        var json = await RenderAsync();
        using var document = JsonDocument.Parse(json);
        var schemas = document.RootElement.GetProperty("components").GetProperty("schemas");

        foreach (var (routeId, expectedPath, schema) in new[]
                 {
                     (Definitions.RouteIds.Access.GetAuthorizationServerMetadata, "/.well-known/oauth-authorization-server", "AuthorizationServerMetadata"),
                     (Definitions.RouteIds.Access.GetJsonWebKeySet, "/.well-known/jwks.json", "PublicJsonWebKeySet"),
                 })
        {
            var (path, method, operation) = PathOperation(document, routeId);
            $"{method.ToUpperInvariant()} {path}".ShouldBe($"GET {expectedPath}", routeId);
            operation.GetProperty("tags").EnumerateArray().Select(tag => tag.GetString()).ShouldBe([Definitions.Tags.Access], routeId);
            Reference(operation, "200").ShouldBe($"#/components/schemas/{schema}", routeId);
            (operation.TryGetProperty("security", out var security) && security.GetArrayLength() > 0).ShouldBeFalse(routeId);
            operation.GetProperty("responses").TryGetProperty("403", out _).ShouldBeFalse(routeId);
        }

        PropertyNames(schemas, "AuthorizationServerMetadata").ShouldBe(
            [
                "issuer",
                "token_endpoint",
                "jwks_uri",
                "response_types_supported",
                "grant_types_supported",
                "token_endpoint_auth_methods_supported",
                "token_endpoint_auth_signing_alg_values_supported",
            ],
            ignoreOrder: true);
        PropertyNames(schemas, "PublicJsonWebKeySet").ShouldBe(["keys"]);
        schemas.GetProperty("PublicJsonWebKeySet").GetProperty("properties").GetProperty("keys").GetProperty("items").GetProperty("$ref").GetString()
            .ShouldBe("#/components/schemas/PublicJsonWebKey");
        PropertyNames(schemas, "PublicJsonWebKey").ShouldBe(["kty", "kid", "use", "alg", "n", "e"], ignoreOrder: true);
        PropertyNames(schemas, "RsaJsonWebKey").ShouldBe(["Kty", "N", "E"], ignoreOrder: true);

        // v1/auth/configuration tells clients whether the exchange is on.
        schemas.GetProperty("AuthConfiguration").GetProperty("properties").GetProperty("TokenExchange").GetProperty("$ref").GetString()
            .ShouldBe("#/components/schemas/TokenExchangeConfiguration");
        PropertyNames(schemas, "TokenExchangeConfiguration").ShouldBe(["Enabled", "WriteConsents"]);
    }

    // The build of the running API (424-395): anonymous under its own tag, so a deployment can check which commit runs.
    // No security, no 403, and a model of its own.
    [Fact]
    public async Task Document_Health_PublishesTheBuildAnonymously()
    {
        var json = await RenderAsync();
        using var document = JsonDocument.Parse(json);
        var schemas = document.RootElement.GetProperty("components").GetProperty("schemas");

        var (path, method, operation) = PathOperation(document, Definitions.RouteIds.Health.GetBuild);
        $"{method.ToUpperInvariant()} {path}".ShouldBe("GET /v1/health/build");
        operation.GetProperty("tags").EnumerateArray().Select(tag => tag.GetString()).ShouldBe([Definitions.Tags.Health]);
        Reference(operation, "200").ShouldBe("#/components/schemas/BuildInfo");
        (operation.TryGetProperty("security", out var security) && security.GetArrayLength() > 0).ShouldBeFalse();
        operation.GetProperty("responses").EnumerateObject().Select(response => response.Name).ShouldBe(["200", "404", "500"], ignoreOrder: true);
        operation.GetProperty("responses").GetProperty("404").TryGetProperty("content", out _).ShouldBeFalse();
        PropertyNames(schemas, "BuildInfo").ShouldBe(["Commit", "BuiltAt", "Release"], ignoreOrder: true);
        schemas.GetProperty("BuildInfo").GetProperty("properties").GetProperty("BuiltAt").GetProperty("format").GetString().ShouldBe("date-time");
    }

    // The public certificate of the authority: a PEM, or the 404 of a deployment without an authority, with its reason.
    [Fact]
    public async Task Document_CertificateAuthority_DeclaresThe404OfADeploymentWithoutOne()
    {
        using var document = JsonDocument.Parse(await RenderAsync());

        var (path, method, operation) = PathOperation(document, Definitions.RouteIds.Access.GetCertificateAuthority);
        $"{method.ToUpperInvariant()} {path}".ShouldBe("GET /v1/access/certificate-authority");
        operation.GetProperty("responses").EnumerateObject().Select(response => response.Name).ShouldBe(["200", "404", "500"], ignoreOrder: true);
        operation.GetProperty("responses").GetProperty("200").GetProperty("content").TryGetProperty("application/x-pem-file", out _).ShouldBeTrue();
        Reference(operation, "404").ShouldBe("#/components/schemas/ErrorResponse");
    }

    // The inline constraints of the routes (Definitions.Routes.Constraints) stay out of the paths: the extension's
    // RouteConstraintFilter strips them, so the SDKs keep the plain parameters of the public URLs.
    [Fact]
    public async Task Document_Paths_HaveNoRouteConstraints()
    {
        var json = await RenderAsync();
        using var document = JsonDocument.Parse(json);

        var operations = document.RootElement.GetProperty("paths").EnumerateObject()
            .SelectMany(path => path.Value.EnumerateObject().Select(operation => (
                Path: path.Name,
                Method: operation.Name.ToUpperInvariant(),
                Id: operation.Value.GetProperty("operationId").GetString())))
            .ToList();
        const string annotations = "/v1/{organization}/{project}/{view}/annotations";
        const string keyValues = "/v1/{organization}/{project}/{view}/key-values";

        foreach (var (routeId, method, expectedPath) in new[]
                 {
                     (Definitions.RouteIds.Annotations.GetAnnotation, "GET", $"{annotations}/{{key}}"),
                     (Definitions.RouteIds.Annotations.SetAnnotation, "POST", $"{annotations}/{{key}}"),
                     (Definitions.RouteIds.Annotations.PatchAnnotation, "PATCH", $"{annotations}/{{key}}"),
                     (Definitions.RouteIds.Annotations.DeleteAnnotation, "DELETE", $"{annotations}/{{key}}"),
                     (Definitions.RouteIds.Annotations.GetDescendants, "GET", $"{annotations}/{{key}}/{{descendants}}"),
                     (Definitions.RouteIds.Annotations.GetAnnotationHistory, "GET", $"{annotations}/{{key}}/history"),
                     (Definitions.RouteIds.Annotations.SetAnnotationsSimple, "POST", $"{annotations}/simple"),
                     (Definitions.RouteIds.Annotations.GetDeletedAnnotations, "GET", $"{annotations}/deleted"),
                     (Definitions.RouteIds.Annotations.GetDeletedAnnotation, "GET", $"{annotations}/deleted/{{key}}"),
                     (Definitions.RouteIds.KeyValues.GetKeyValues, "GET", keyValues),
                     (Definitions.RouteIds.KeyValues.GetKeyValue, "GET", $"{keyValues}/{{key}}"),
                     (Definitions.RouteIds.KeyValues.GetKeyValueUsage, "GET", "/v1/{organization}/{project}/usage/key-values"),
                 })
        {
            operations.Where(operation => operation.Id == routeId && operation.Method == method).Select(operation => operation.Path)
                .ShouldHaveSingleItem(routeId).ShouldBe(expectedPath, routeId);
        }

        operations.Select(operation => operation.Path).Where(path => path.Contains(':') || path.Contains("regex", StringComparison.Ordinal)).ShouldBeEmpty();
    }

    // The scopes of a machine (424-79): one list on the create model and the machine, of one shared enum of the 11
    // scopes without a default, so both SDKs have one type for it and send nothing on their own. The presets and the
    // separate management list are gone, also from every description.
    [Fact]
    public async Task Document_Scopes_AreAListOfTheSharedMachineScopeEnum()
    {
        var json = await RenderAsync();
        using var document = JsonDocument.Parse(json);
        var schemas = document.RootElement.GetProperty("components").GetProperty("schemas");

        foreach (var name in new[] { "MachineAccess", "MachineAccessCreate" })
        {
            PropertyNames(schemas, name).ShouldNotContain("Scope", name);
            PropertyNames(schemas, name).ShouldNotContain("ManagementScopes", name);

            var property = schemas.GetProperty(name).GetProperty("properties").GetProperty("Scopes");
            property.GetProperty("type").GetString().ShouldBe("array", name);
            property.GetProperty("items").GetProperty("$ref").GetString().ShouldBe("#/components/schemas/MachineScope", name);
            property.TryGetProperty("default", out _).ShouldBeFalse(name);
        }

        // Not required on the create model: a body without the list reaches the handler, whose 400 names the runtime scopes.
        (schemas.GetProperty("MachineAccessCreate").TryGetProperty("required", out var required) ? required.EnumerateArray().Select(item => item.GetString()) : [])
            .ShouldNotContain("Scopes");

        var scope = schemas.GetProperty("MachineScope");
        scope.GetProperty("type").GetString().ShouldBe("string");
        scope.GetProperty("enum").EnumerateArray().Select(value => value.GetString()).ShouldBe(
            [
                "AnnotationRead",
                "AnnotationWrite",
                "ConfigurationRead",
                "ConfigurationWrite",
                "SecretsRead",
                "SecretsWrite",
                "ConfigurationTransfer",
                "SchemaWrite",
                "TemplateWrite",
                "AnnotationManage",
                "KeyValueManage",
            ]);
        scope.TryGetProperty("default", out _).ShouldBeFalse("a scope is only ever granted on purpose");

        // One scope type: no preset enum, no management enum and no enum per list.
        schemas.EnumerateObject().Select(schema => schema.Name).Where(name => name.Contains("Scope", StringComparison.Ordinal)).ShouldBe(["MachineScope"]);

        foreach (var stale in new[] { "DefaultRead", "SecretsReadWrite", "AnnotationReadWrite", "ConfigurationReadWrite", "Default.Read", "Annotation.ReadWrite", "Configuration.ReadWrite", "Configuration.Secrets" })
        {
            json.ShouldNotContain(stale, Case.Sensitive);
        }
    }

    // Spec 7.5 and 8.2: every operation a machine may call documents a 403 that names exactly the machine scopes it
    // needs (the key/value ones also the secret rights and the mTLS rule), and no 401 names a scope: a machine without
    // one is authenticated and gets 403. The routes for users only document the 401 of User.Impersonation and a 403 for
    // machines. Every operation of the document is in one of the tables, so a new one cannot forget its scopes.
    [Fact]
    public async Task Document_EveryOperationForMachines_NamesItsScopesInIts403()
    {
        var json = await RenderAsync();
        using var document = JsonDocument.Parse(json);
        var operations = document.RootElement.GetProperty("paths").EnumerateObject()
            .SelectMany(path => path.Value.EnumerateObject())
            .Select(operation => (Id: operation.Value.GetProperty("operationId").GetString()!, Method: operation.Name, Responses: operation.Value.GetProperty("responses")))
            .ToList();
        var machineOperations = MachineOperations();

        operations.Select(operation => operation.Id).Distinct()
            .ShouldBe([.. machineOperations.Keys, .. UserOnlyOperations, .. AnonymousOperations], ignoreOrder: true);

        foreach (var (id, method, responses) in operations)
        {
            var unauthorized = responses.TryGetProperty("401", out var response401) ? response401.GetProperty("description").GetString()! : string.Empty;
            NamedScopes(unauthorized).ShouldBeEmpty(id);

            if (machineOperations.TryGetValue(id, out var expected))
            {
                var forbidden = responses.GetProperty("403");
                var description = forbidden.GetProperty("description").GetString()!;
                description.ShouldBe(ForbiddenOf(expected.Forbidden, method, id), id);
                NamedScopes(description).ShouldBe(expected.Scopes, ignoreOrder: true, customMessage: id);
                forbidden.GetProperty("content").GetProperty(Definitions.ContentTypes.Json).GetProperty("schema").GetProperty("$ref").GetString()
                    .ShouldBe("#/components/schemas/ErrorResponse", id);
            }
            else if (UserOnlyOperations.Contains(id))
            {
                unauthorized.ShouldBe(
                    OperationAccess.StepUp.Contains(id) ? Definitions.Descriptions.ResponseUnauthorizedStepUpUserOnly : Definitions.Descriptions.ResponseUnauthorizedUserOnly,
                    id);
                var description = responses.GetProperty("403").GetProperty("description").GetString()!;
                description.ShouldStartWith(Definitions.Descriptions.ResponseForbiddenUserOnly, customMessage: id, caseSensitivity: Case.Sensitive);
                NamedScopes(description).ShouldBeEmpty(id);
            }
            else if (id is Definitions.RouteIds.Access.RenewMachineCertificate)
            {
                // Only a machine with its certificate calls it, and only the plan of its organization refuses it (424-458).
                var description = responses.GetProperty("403").GetProperty("description").GetString()!;
                description.ShouldContain(ErrorCodes.FeatureNotInPlan);
                NamedScopes(description).ShouldBeEmpty(id);
            }
            else
            {
                responses.TryGetProperty("403", out _).ShouldBeFalse(id);
            }
        }

        // The texts of spec 8.2, as the clients read them.
        Definitions.Descriptions.ResponseForbiddenAnnotationRead.ShouldBe(Definitions.Descriptions.ResponseForbidden + " A machine needs the scope Annotation.Read (AccessDenied).");
        Definitions.Descriptions.ResponseForbiddenManagementSchemaWrite.ShouldBe(Definitions.Descriptions.ResponseForbidden + " A machine needs the scopes Configuration.Write and Schema.Write (AccessDenied).");
        Definitions.Descriptions.ResponseUnauthorized.ShouldBe("Authentication issues: missing or invalid credentials, a user token without User.Impersonation, or a machine the project does not know or whose credential kind it does not enable.");
        Definitions.Descriptions.ResponseUnauthorizedUserOnly.ShouldContain(Scopes.User.Impersonation);
        Definitions.Descriptions.ResponseForbiddenUserOnly.ShouldContain("a machine is refused (ErrorCode AccessDenied)");
    }

    // 424-96 §3: the security requirements say who may call an operation, OR between the requirement objects and AND
    // inside one (written "apiKey+mtls" here). An operation for machines takes a bearer token, the API key, the client
    // certificate or both, one for users only no machine credential, the renewal the certificate alone or with the API
    // key, and an anonymous one nothing. Exact sets: a requirement object without a scheme would mean no authentication.
    [Fact]
    public async Task Document_SecurityRequirements_MatchWhoMayCall()
    {
        var json = await RenderAsync();
        using var document = JsonDocument.Parse(json);
        var schemes = document.RootElement.GetProperty("components").GetProperty("securitySchemes");
        var hasIntegrated = schemes.TryGetProperty(Definitions.SecuritySchemas.Integrated, out _);
        var operations = document.RootElement.GetProperty("paths").EnumerateObject()
            .SelectMany(path => path.Value.EnumerateObject())
            .Select(operation => (Id: operation.Value.GetProperty("operationId").GetString()!, Operation: operation.Value))
            .ToList();
        var machineOperations = MachineOperations();
        var both = $"{Definitions.SecuritySchemas.ApiKey}+{Definitions.SecuritySchemas.Mtls}";
        string[] forMachines = hasIntegrated
            ? [Definitions.SecuritySchemas.Manual, Definitions.SecuritySchemas.Integrated, Definitions.SecuritySchemas.ApiKey, Definitions.SecuritySchemas.Mtls, both]
            : [Definitions.SecuritySchemas.Manual, Definitions.SecuritySchemas.ApiKey, Definitions.SecuritySchemas.Mtls, both];

        foreach (var (id, operation) in operations)
        {
            var requirements = Requirements(operation);
            requirements.ShouldNotContain(string.Empty, id);

            if (machineOperations.ContainsKey(id))
            {
                requirements.ShouldBe(forMachines, ignoreOrder: true, customMessage: id);
            }
            else if (UserOnlyOperations.Contains(id))
            {
                requirements.ShouldContain(Definitions.SecuritySchemas.Manual, id);
                requirements.SelectMany(requirement => requirement.Split('+')).ShouldNotContain(Definitions.SecuritySchemas.ApiKey, id);
                requirements.SelectMany(requirement => requirement.Split('+')).ShouldNotContain(Definitions.SecuritySchemas.Mtls, id);
            }
            else if (id == Definitions.RouteIds.Access.RenewMachineCertificate)
            {
                requirements.ShouldBe([Definitions.SecuritySchemas.Mtls, both]);
            }
            else
            {
                AnonymousOperations.ShouldContain(id);
                operation.TryGetProperty("security", out _).ShouldBeFalse(id);
            }
        }

        // The schemes the requirements reference; the two of the machines come from their document filters.
        schemes.GetProperty(Definitions.SecuritySchemas.Manual).GetProperty("description").GetString().ShouldBe(Definitions.Descriptions.SecureManual);

        foreach (var (name, header, description) in new[]
                 {
                     (Definitions.SecuritySchemas.ApiKey, "Authorization", Definitions.Descriptions.SecureApiKey),
                     (Definitions.SecuritySchemas.Mtls, "X-ARR-ClientCert", Definitions.Descriptions.SecureMtls),
                 })
        {
            var scheme = schemes.GetProperty(name);
            scheme.GetProperty("type").GetString().ShouldBe("apiKey", name);
            scheme.GetProperty("in").GetString().ShouldBe("header", name);
            scheme.GetProperty("name").GetString().ShouldBe(header, name);
            scheme.GetProperty("description").GetString().ShouldBe(description, name);
        }
    }

    // The marks of the functions, which decide at runtime who may call one (FunctionCallers) and from which the document
    // filter writes the requirements, and the tables of these tests are two entries of one fact: a function that is
    // marked one way and listed the other fails here, so opening one to machines takes two edits. The configuration of
    // the platform's own clients is the one HTTP function outside the document.
    [Fact]
    public async Task MarksOfTheFunctions_MatchTheTablesOfTheTests()
    {
        OperationsMarked<UserOnlyAttribute>().ShouldBe(UserOnlyOperations, ignoreOrder: true);
        OperationsMarked<MachineAllowedAttribute>().ShouldBe([.. MachineOperations().Keys, .. AnonymousOperations, $"no operation: {nameof(InternalClientsHttp.GetClientsConfiguration)}"], ignoreOrder: true);
        OperationAccess.Machines.ShouldBe([.. MachineOperations().Keys, .. AnonymousOperations], ignoreOrder: true);

        var json = await RenderAsync();
        using var document = JsonDocument.Parse(json);

        AnonymousOperations.Where(id => Operation(document, id).TryGetProperty("security", out _))
            .ShouldBe(OperationAccess.CertificateRenewal, ignoreOrder: true);
    }

    // Spec 3 and 4: the 400 of a new machine names an undefined scope and a list without a runtime scope, and its 403
    // and those of the reset, the federation rules and the delete name the role the scopes of the machine need.
    [Fact]
    public async Task Document_MachineRoutes_NameTheScopeRulesInTheir400AndTheRoleRuleInTheir403()
    {
        var json = await RenderAsync();
        using var document = JsonDocument.Parse(json);

        Operation(document, Definitions.RouteIds.Access.CreateMachineAccess).GetProperty("responses").GetProperty("400").GetProperty("description").GetString()
            .ShouldBe("The annotation key is not valid (ErrorCode InvalidKey), a scope doesn't exist, the scopes have no runtime scope, or the project does not enable the credential kind or its shared certificate, or every kind it enables is turned off by the deployment (ErrorCode MachineAccessNotSupported).");

        foreach (var routeId in new[] { Definitions.RouteIds.Access.CreateMachineAccess, Definitions.RouteIds.Access.ResetMachineAccess, Definitions.RouteIds.Access.SetMachineFederationRules, Definitions.RouteIds.Access.DeleteMachineAccess })
        {
            Operation(document, routeId).GetProperty("responses").GetProperty("403").GetProperty("description").GetString()
                .ShouldBe(WithReadOnlyRefusal(Definitions.Descriptions.ResponseForbiddenMachineScopes), routeId);
        }

        Definitions.Descriptions.ResponseForbiddenMachineScopes.ShouldBe(
            Definitions.Descriptions.ResponseForbiddenUserOnly
            + " Creating a machine, resetting it, replacing its federation rules or deleting it needs the Contributor role, ContributorWithSecrets when the machine has a Secrets scope and Administrator when it has a management scope (ErrorCode AccessDenied)."
            + " Creating, resetting or replacing the federation rules of a machine with a Secrets scope is refused when the token acts through an actor that may not reveal secrets (ErrorCode ActorRestricted).");
    }

    // 424-458: what the deployment turned off, and what the plan of the organization doesn't include, is a 409 whose code
    // tells the two apart. A read of what exists and an update of it name the deployment only.
    [Theory]
    [InlineData(Definitions.RouteIds.Access.CreateMachineAccess, true)]
    [InlineData(Definitions.RouteIds.Access.IssueSharedCertificate, true)]
    [InlineData(Definitions.RouteIds.Access.SetMachineAuthentication, true)]
    [InlineData(Definitions.RouteIds.KeyValues.SetKeyValue, true)]
    [InlineData(Definitions.RouteIds.KeyValues.ProtectKeyValues, true)]
    [InlineData(Definitions.RouteIds.KeyValues.ImportKeyValues, false)]
    [InlineData(Definitions.RouteIds.KeyValues.SetKeyValuePolicy, true)]
    [InlineData(Definitions.RouteIds.Access.ResetMachineAccess, false)]
    [InlineData(Definitions.RouteIds.KeyValues.GetKeyValue, false)]
    [InlineData(Definitions.RouteIds.KeyValues.GetKeyValueVersion, false)]
    [InlineData(Definitions.RouteIds.KeyValues.GetKeyValueVersionDiff, false)]
    [InlineData(Definitions.RouteIds.KeyValues.GetKeyValueVersionDiffCustom, false)]
    [InlineData(Definitions.RouteIds.KeyValues.ExportKeyValues, false)]
    [InlineData(Definitions.RouteIds.KeyValues.RotateKeyValueKey, false)]
    [InlineData(Definitions.RouteIds.KeyValues.VerifyByok, false)]
    [InlineData(Definitions.RouteIds.Configuration.GetResolvedConfiguration, false)]
    public async Task Document_AFeatureThatCantBeUsed_IsA409WithItsCode(string routeId, bool namesThePlan)
    {
        var json = await RenderAsync();
        using var document = JsonDocument.Parse(json);

        var conflict = Operation(document, routeId).GetProperty("responses").GetProperty("409");
        conflict.GetProperty("content").GetProperty("application/json").GetProperty("schema").GetProperty("$ref").GetString().ShouldBe("#/components/schemas/ErrorResponse");
        var description = conflict.GetProperty("description").GetString()!;
        description.ShouldContain(ErrorCodes.FeatureNotOffered);
        description.Contains(ErrorCodes.FeatureNotInPlan, StringComparison.Ordinal).ShouldBe(namesThePlan, description);
    }

    // 424-458: a machine whose credential kind the plan dropped is refused with 403 once its time is over, wherever a
    // machine may call.
    [Fact]
    public async Task Document_TheRefusalOfAMachineWhoseKindEnded_IsNamedWhereMachinesMayCall()
    {
        var json = await RenderAsync();
        using var document = JsonDocument.Parse(json);

        foreach (var id in MachineOperations().Keys)
        {
            var responses = Operation(document, id).GetProperty("responses");
            responses.GetProperty("403").GetProperty("description").GetString()!.ShouldContain(ErrorCodes.FeatureNotInPlan, customMessage: id);
        }

        Operation(document, Definitions.RouteIds.Access.RenewMachineCertificate).GetProperty("responses").GetProperty("403").GetProperty("description").GetString()!
            .ShouldContain(ErrorCodes.FeatureNotInPlan);
        Definitions.Descriptions.ResponseForbiddenUserOnly.ShouldNotContain(ErrorCodes.FeatureNotInPlan);
    }

    // 424-102: every route that answers MachineAccessNotSupportedException declares its 400 with the code.
    [Theory]
    [InlineData(Definitions.RouteIds.Access.CreateMachineAccess)]
    [InlineData(Definitions.RouteIds.Access.ResetMachineAccess)]
    [InlineData(Definitions.RouteIds.Access.IssueSharedCertificate)]
    public async Task Document_MachineAccessRefusals_NameTheirErrorCodeInTheir400(string routeId)
    {
        var json = await RenderAsync();
        using var document = JsonDocument.Parse(json);

        Operation(document, routeId).GetProperty("responses").GetProperty("400").GetProperty("description").GetString()
            .ShouldNotBeNull().ShouldContain(ErrorCodes.MachineAccessNotSupported, Case.Sensitive);
    }

    // A kind whose configuration the deployment lacks answers 501 MachineAccessNotConfigured on create, reset and delete.
    [Theory]
    [InlineData(Definitions.RouteIds.Access.CreateMachineAccess)]
    [InlineData(Definitions.RouteIds.Access.ResetMachineAccess)]
    [InlineData(Definitions.RouteIds.Access.DeleteMachineAccess)]
    public async Task Document_MachineRoutes_DeclareTheir501(string routeId)
    {
        var json = await RenderAsync();
        using var document = JsonDocument.Parse(json);

        Operation(document, routeId).GetProperty("responses").GetProperty("501").GetProperty("description").GetString()
            .ShouldBe(Definitions.Descriptions.ResponseNotImplementedMachineAccess);
    }

    // Replacing a trusted issuer redirects the tokens of the machines whose rules name it, so an actor under
    // NoSecretReveal may not; the delete stays open.
    [Fact]
    public async Task Document_SetFederatedIssuer_NamesTheActorRestrictionInIts403()
    {
        var json = await RenderAsync();
        using var document = JsonDocument.Parse(json);

        Operation(document, Definitions.RouteIds.Access.SetFederatedIssuer).GetProperty("responses").GetProperty("403").GetProperty("description").GetString()
            .ShouldBe(WithReadOnlyRefusal(Definitions.Descriptions.ResponseForbiddenFederatedIssuerReplace));
        Operation(document, Definitions.RouteIds.Access.DeleteFederatedIssuer).GetProperty("responses").GetProperty("403").GetProperty("description").GetString()
            .ShouldBe(WithReadOnlyRefusal(Definitions.Descriptions.ResponseForbiddenUserOnly));

        Definitions.Descriptions.ResponseForbiddenFederatedIssuerReplace.ShouldBe(
            Definitions.Descriptions.ResponseForbiddenUserOnly
            + " Replacing an existing trusted issuer is refused when the token acts through an actor that may not reveal secrets (ErrorCode ActorRestricted).");
    }

    // A role that reads secrets gives a person secret reads, so an actor under NoSecretReveal may not grant it: the 403
    // of the grant, the member's role change and the invitation name it; the revoke does not.
    [Fact]
    public async Task Document_RoleGrants_NameTheActorRestrictionInTheir403()
    {
        var json = await RenderAsync();
        using var document = JsonDocument.Parse(json);

        foreach (var routeId in new[] { Definitions.RouteIds.Access.GrantUserAccess, Definitions.RouteIds.Access.SetMemberRole, Definitions.RouteIds.Access.CreateInvitation })
        {
            Operation(document, routeId).GetProperty("responses").GetProperty("403").GetProperty("description").GetString()
                .ShouldBe(WithReadOnlyRefusal(Definitions.Descriptions.ResponseForbiddenRoleGrant), routeId);
        }

        Operation(document, Definitions.RouteIds.Access.RevokeUserAccess).GetProperty("responses").GetProperty("403").GetProperty("description").GetString()
            .ShouldBe(WithReadOnlyRefusal(Definitions.Descriptions.ResponseForbiddenUserOnly));

        Definitions.Descriptions.ResponseForbiddenRoleGrant.ShouldBe(
            Definitions.Descriptions.ResponseForbiddenUserOnly
            + " Granting the role ContributorWithSecrets or higher is refused when the token acts through an actor that may not reveal secrets (ErrorCode ActorRestricted).");
    }

    // The step-up (Auth:StepUp, RFC 9470): exactly the operations of OperationAccess.StepUp document a 401 with an
    // ErrorResponse and the WWW-Authenticate challenge, with the 401 text of their callers plus the step-up; every other
    // 401 stays without a body.
    [Fact]
    public async Task Document_StepUpOperations_DocumentTheChallengeInTheir401()
    {
        var json = await RenderAsync();
        using var document = JsonDocument.Parse(json);
        var withBody = document.RootElement.GetProperty("paths").EnumerateObject()
            .SelectMany(path => path.Value.EnumerateObject())
            .Where(operation => operation.Value.GetProperty("responses").TryGetProperty("401", out var response) && response.TryGetProperty("content", out _))
            .Select(operation => operation.Value.GetProperty("operationId").GetString()!)
            .ToList();

        withBody.ShouldBe(OperationAccess.StepUp, ignoreOrder: true);

        foreach (var id in OperationAccess.StepUp)
        {
            var response = Operation(document, id).GetProperty("responses").GetProperty("401");
            response.GetProperty("content").GetProperty(Definitions.ContentTypes.Json).GetProperty("schema").GetProperty("$ref").GetString()
                .ShouldBe("#/components/schemas/ErrorResponse", id);
            response.GetProperty("headers").GetProperty("WWW-Authenticate").GetProperty("description").GetString()
                .ShouldBe(Definitions.Descriptions.StepUpChallenge, id);
            response.GetProperty("description").GetString()
                .ShouldBe(UserOnlyOperations.Contains(id) ? Definitions.Descriptions.ResponseUnauthorizedStepUpUserOnly : Definitions.Descriptions.ResponseUnauthorizedStepUp, id);
        }

        Definitions.Descriptions.ResponseUnauthorizedStepUpUserOnly.ShouldStartWith(Definitions.Descriptions.ResponseUnauthorizedUserOnly, Case.Sensitive);
        Definitions.Descriptions.ResponseUnauthorizedStepUp.ShouldStartWith(Definitions.Descriptions.ResponseUnauthorized, Case.Sensitive);
        Definitions.Descriptions.StepUpUnauthorized.ShouldContain("insufficient_user_authentication");
        Definitions.Descriptions.SecretsWithheld.ShouldContain(SecretRights.WithheldByStepUp);
    }

    // An actor under NoSecretReveal refuses the reads of secret values (ActorRestricted), never the writes: only the 403
    // of the reads names it.
    [Fact]
    public async Task Document_SecretReads_NameTheActorRestrictionInTheir403_AndWritesDoNot()
    {
        var json = await RenderAsync();
        using var document = JsonDocument.Parse(json);
        string[] reads =
        [
            Definitions.RouteIds.KeyValues.GetKeyValue,
            Definitions.RouteIds.KeyValues.GetKeyValueVersion,
            Definitions.RouteIds.KeyValues.GetKeyValueVersionDiff,
            Definitions.RouteIds.KeyValues.GetKeyValueVersionDiffCustom,
            Definitions.RouteIds.KeyValues.ExportKeyValues,
        ];
        string[] writes =
        [
            Definitions.RouteIds.KeyValues.SetKeyValue,
            Definitions.RouteIds.KeyValues.DeleteKeyValue,
            Definitions.RouteIds.KeyValues.RestoreKeyValues,
            Definitions.RouteIds.KeyValues.ProtectKeyValues,
            Definitions.RouteIds.KeyValues.ImportKeyValues,
        ];

        foreach (var routeId in reads.Concat(writes))
        {
            var description = Operation(document, routeId).GetProperty("responses").GetProperty("403").GetProperty("description").GetString()!;
            description.Contains("(ErrorCode ActorRestricted)", StringComparison.Ordinal).ShouldBe(reads.Contains(routeId), routeId);
        }

        Definitions.Descriptions.ResponseMtlsRequiredRead.ShouldBe(
            "Secret rights are missing (ErrorCode AccessDenied), the project gives its secrets only to other machines: those with a certificate, or these and federated ones (ErrorCode MtlsRequired), or only federated ones (ErrorCode FederationRequired), the token acts for the user through an actor that may not reveal secrets (ErrorCode ActorRestricted), the machine is restricted to an annotation (ErrorCode AnnotationRestricted), or it is one whose credential kind the plan of its organization doesn't include any more (ErrorCode FeatureNotInPlan).");
    }

    // An actor under NoSecretReveal may not give the secrets to more machines, by the key/value policy or by a credential
    // kind of the project: the 403 of both name it, their reads don't (424-480).
    [Fact]
    public async Task Document_TheMachinesThatGetSecrets_NameTheActorRestrictionTheConflictAndTheReason()
    {
        var json = await RenderAsync();
        using var document = JsonDocument.Parse(json);

        ResponseDescription(Definitions.RouteIds.KeyValues.SetKeyValuePolicy, "403").ShouldBe(WithReadOnlyRefusal(Definitions.Descriptions.ResponseForbiddenKeyValuePolicy));
        ResponseDescription(Definitions.RouteIds.Access.SetMachineAuthentication, "403").ShouldBe(WithReadOnlyRefusal(Definitions.Descriptions.ResponseForbiddenMachineAuthentication));
        ResponseDescription(Definitions.RouteIds.KeyValues.GetKeyValuePolicy, "403").ShouldNotContain(ErrorCodes.ActorRestricted);
        ResponseDescription(Definitions.RouteIds.Access.GetMachineAuthentication, "403").ShouldNotContain(ErrorCodes.ActorRestricted);
        ResponseDescription(Definitions.RouteIds.KeyValues.SetKeyValuePolicy, "400").ShouldContain(ErrorCodes.InvalidSecretDelivery);
        ResponseDescription(Definitions.RouteIds.KeyValues.SetKeyValuePolicy, "409").ShouldContain(ErrorCodes.SecretDeliveryKindNotAvailable);
        Definitions.Descriptions.SecretsWithheld.ShouldContain(SecretRights.WithheldByMtls);
        Definitions.Descriptions.SecretsWithheld.ShouldContain(SecretRights.WithheldByFederation);

        var schemas = document.RootElement.GetProperty("components").GetProperty("schemas");
        var policy = schemas.GetProperty("KeyValuePolicy").GetProperty("properties");
        policy.TryGetProperty("SecretDeliveryKinds", out _).ShouldBeTrue();
        policy.TryGetProperty("SecretDeliveryOptions", out _).ShouldBeTrue();
        policy.TryGetProperty("RequireMtlsForSecretDelivery", out _).ShouldBeTrue("older clients read it");
        schemas.GetProperty("KeyValuePolicyUpdate").GetProperty("properties").TryGetProperty("SecretDeliveryKinds", out _).ShouldBeTrue();

        string ResponseDescription(string routeId, string status)
        {
            return Operation(document, routeId).GetProperty("responses").GetProperty(status).GetProperty("description").GetString()!;
        }
    }

    // Spec 424-302, 2.5: the 403 of every user operation that is not a GET and not in ReadOnlyOperations ends with the
    // refusal of ReadOnly (ActorReadOnly), once; no other operation names it, and the anonymous ones have no 403. The
    // writes a person can allow to a client app (424-335) name the ask and WriteConsentRequired in the same sentence.
    [Fact]
    public async Task Document_UserOperationsThatChange_NameActorReadOnlyInTheir403()
    {
        var json = await RenderAsync();
        using var document = JsonDocument.Parse(json);
        var operations = document.RootElement.GetProperty("paths").EnumerateObject()
            .SelectMany(path => path.Value.EnumerateObject())
            .Select(operation => (Id: operation.Value.GetProperty("operationId").GetString()!, Method: operation.Name, Operation: operation.Value))
            .ToList();
        var named = new List<string>();

        foreach (var (id, method, operation) in operations)
        {
            if (!operation.GetProperty("responses").TryGetProperty("403", out var forbidden))
            {
                AnonymousOperations.ShouldContain(id);
                continue;
            }

            var description = forbidden.GetProperty("description").GetString()!;
            var refused = id is not Definitions.RouteIds.Access.RenewMachineCertificate && IsRefusedUnderReadOnly(method, id);
            var needsConsent = refused && WriteConsentOperations.All.Contains(id);
            description.EndsWith($" {Definitions.Descriptions.ForbiddenActorReadOnly}", StringComparison.Ordinal).ShouldBe(refused && !needsConsent, $"{method} {id}");
            description.EndsWith($" {Definitions.Descriptions.ForbiddenActorNeedsConsent}", StringComparison.Ordinal).ShouldBe(needsConsent, $"{method} {id}");
            description.Split(ErrorCodes.ActorReadOnly).Length.ShouldBe(refused ? 2 : 1, $"{method} {id}");

            // The operations no actor may call name ActorRestricted instead, once (spec 424-390, decision 10).
            description.EndsWith($" {Definitions.Descriptions.ForbiddenActorRefused}", StringComparison.Ordinal).ShouldBe(ActorRefusedOperations.All.Contains(id), $"{method} {id}");
            description.Split(Definitions.Descriptions.ForbiddenActorRefused).Length.ShouldBe(ActorRefusedOperations.All.Contains(id) ? 2 : 1, $"{method} {id}");

            if (refused)
            {
                named.Add(id);
            }
        }

        named.Count.ShouldBeGreaterThan(60);
        named.ShouldContain(Definitions.RouteIds.Access.CreateAccount);
        named.ShouldContain(Definitions.RouteIds.Access.JoinExhibition);
        named.ShouldContain(Definitions.RouteIds.Transfers.StartViewExport);
        named.ShouldNotContain(Definitions.RouteIds.Annotations.FindDeletedAnnotations);
        named.ShouldNotContain(Definitions.RouteIds.KeyValues.ExportKeyValues);
        ReadOnlyOperations.All.ShouldBeSubsetOf(operations.Where(operation => operation.Method == "post").Select(operation => operation.Id));
        WriteConsentOperations.All.ShouldBeSubsetOf(named);
    }

    // The lifecycle of an organization, a project and a view (424-390): the routes, under the Access tag and the Annotations
    // tag of the other view routes, for users only; the changes need the typed name (a required confirm), a recent sign-in
    // (their 401 with the challenge) and no actor (ActorRestricted in their 403), and answer 202 with the deletion (200
    // with the target for a restore); every refusal that can occur has an ErrorResponse.
    [Fact]
    public async Task Document_DeletionOperations_ArePublished()
    {
        var json = await RenderAsync();
        using var document = JsonDocument.Parse(json);
        var expected = new (string Id, string Method, string Path, string Tag, string Success, string Schema, string[] Errors)[]
        {
            (Definitions.RouteIds.Access.GetAccessPointDeletionPreview, "get", "/v1/access/points/{key}/deletion-preview", Definitions.Tags.Access, "200", "DeletionPreview", ["403", "404"]),
            (Definitions.RouteIds.Access.DeleteAccessPoint, "delete", "/v1/access/points/{key}", Definitions.Tags.Access, "202", "AccessPointDeletion", ["400", "401", "403", "404", "409"]),
            (Definitions.RouteIds.Access.GetAccessPointDeletion, "get", "/v1/access/points/{key}/deletion", Definitions.Tags.Access, "200", "AccessPointDeletion", ["403", "404"]),
            (Definitions.RouteIds.Access.GetDeletions, "get", "/v1/access/deletions", Definitions.Tags.Access, "200", "DeletionList", ["403", "404"]),
            (Definitions.RouteIds.Access.RestoreAccessPoint, "post", "/v1/access/points/{key}/restore", Definitions.Tags.Access, "200", "AccessPoint", ["400", "401", "403", "404", "409"]),
            (Definitions.RouteIds.Access.PurgeAccessPoint, "post", "/v1/access/points/{key}/purge", Definitions.Tags.Access, "202", "AccessPointDeletion", ["400", "401", "403", "404", "409"]),
            (Definitions.RouteIds.Views.GetViewDeletionPreview, "get", "/v1/{organization}/{project}/views/{view}/deletion-preview", Definitions.Tags.Annotations, "200", "DeletionPreview", ["403", "404", "409"]),
            (Definitions.RouteIds.Views.DeleteView, "delete", "/v1/{organization}/{project}/views/{view}", Definitions.Tags.Annotations, "202", "ViewDeletion", ["400", "401", "403", "404", "409"]),
            (Definitions.RouteIds.Views.GetViewDeletion, "get", "/v1/{organization}/{project}/views/{view}/deletion", Definitions.Tags.Annotations, "200", "ViewDeletion", ["403", "404"]),
            (Definitions.RouteIds.Views.RestoreView, "post", "/v1/{organization}/{project}/views/{view}/restore", Definitions.Tags.Annotations, "200", "View", ["400", "401", "403", "404", "409"]),
            (Definitions.RouteIds.Views.PurgeView, "post", "/v1/{organization}/{project}/views/{view}/purge", Definitions.Tags.Annotations, "202", "ViewDeletion", ["400", "401", "403", "404", "409"]),
        };

        foreach (var (id, method, path, tag, success, schema, errors) in expected)
        {
            var (actualPath, actualMethod, operation) = PathOperation(document, id);
            actualPath.ShouldBe(path, id);
            actualMethod.ShouldBe(method, id);
            operation.GetProperty("tags").EnumerateArray().Select(item => item.GetString()).ShouldBe([tag], id);
            Reference(operation, success).ShouldBe($"#/components/schemas/{schema}", id);
            UserOnlyOperations.ShouldContain(id);

            foreach (var status in errors)
            {
                Reference(operation, status).ShouldBe("#/components/schemas/ErrorResponse", $"{id} {status}");
            }

            var isChange = ActorRefusedOperations.All.Contains(id);
            OperationAccess.StepUp.Contains(id).ShouldBe(isChange, id);
            var confirm = operation.TryGetProperty("parameters", out var parameters)
                ? parameters.EnumerateArray().Where(parameter => parameter.GetProperty("name").GetString() == Definitions.Parameters.Confirm).ToList()
                : new List<JsonElement>();

            if (isChange)
            {
                var parameter = confirm.ShouldHaveSingleItem(id);
                parameter.GetProperty("in").GetString().ShouldBe("query", id);
                parameter.GetProperty("required").GetBoolean().ShouldBeTrue(id);
                operation.GetProperty("responses").GetProperty("403").GetProperty("description").GetString()
                    .ShouldEndWith($" {Definitions.Descriptions.ForbiddenActorRefused}", Case.Sensitive, id);
                operation.GetProperty("responses").GetProperty("400").GetProperty("description").GetString()!.ShouldContain(ErrorCodes.ConfirmationRequired);
            }
            else
            {
                confirm.ShouldBeEmpty(id);
                operation.GetProperty("responses").GetProperty("401").TryGetProperty("content", out _).ShouldBeFalse(id);
            }
        }

        // The list of views takes the deleted views too, for users with the Administrator role.
        var views = Operation(document, Definitions.RouteIds.Views.GetViews).GetProperty("parameters").EnumerateArray()
            .Select(parameter => parameter.GetProperty("name").GetString())
            .ToList();
        views.ShouldContain(Definitions.Parameters.IncludeDeleted);

        // A deleted view is neither registered again nor changed: the view service answers 409 ViewDeleted.
        foreach (var id in new[] { Definitions.RouteIds.Views.CreateView, Definitions.RouteIds.Views.UpdateView })
        {
            var operation = Operation(document, id);
            Reference(operation, "409").ShouldBe("#/components/schemas/ErrorResponse", id);
            operation.GetProperty("responses").GetProperty("409").GetProperty("description").GetString()!.ShouldContain(ErrorCodes.ViewDeleted, customMessage: id);
        }

        var schemas = document.RootElement.GetProperty("components").GetProperty("schemas");
        PropertyNames(schemas, "View").ShouldContain("Deletion");
        PropertyNames(schemas, "AccessPoint").ShouldContain("Deletion");
        PropertyNames(schemas, "DeletionList").ShouldBe(["Items"]);
        PropertyNames(schemas, "AccessPointDeletion").ShouldContain("CanRestore");
        PropertyNames(schemas, "ViewDeletion").ShouldContain("WasRegistered");
    }

    // The write consents of a person (424-335): under the Access tag, for users only, without a machine credential. Only the
    // approval asks for a recent sign-in. The members of the answers are required, so the generated types have them without
    // "?", and WriteConsentStatus carries one of its two.
    [Fact]
    public async Task Document_WriteConsentOperations_ArePublished()
    {
        var json = await RenderAsync();
        using var document = JsonDocument.Parse(json);
        var expected = new (string Id, string Method, string Path, string? Schema, string[] Statuses)[]
        {
            (Definitions.RouteIds.Access.RequestWriteConsent, "post", "/v1/access/account/write-consents", "WriteConsentStatus", ["200", "400", "401", "403", "404", "409", "500"]),
            (Definitions.RouteIds.Access.GetWriteConsents, "get", "/v1/access/account/write-consents", null, ["200", "401", "403", "500"]),
            (Definitions.RouteIds.Access.RevokeWriteConsent, "delete", "/v1/access/account/write-consents/{id}", null, ["204", "401", "403", "404", "500"]),
            (Definitions.RouteIds.Access.FindWriteConsentRequest, "post", "/v1/access/write-consents/lookup", "WriteConsentRequest", ["200", "400", "401", "403", "404", "500"]),
            (Definitions.RouteIds.Access.ApproveWriteConsent, "post", "/v1/access/write-consents/approve", "WriteConsent", ["200", "400", "401", "403", "404", "500"]),
        };

        foreach (var (id, method, path, schema, statuses) in expected)
        {
            var (actualPath, actualMethod, operation) = PathOperation(document, id);
            actualPath.ShouldBe(path, id);
            actualMethod.ShouldBe(method, id);
            operation.GetProperty("tags").EnumerateArray().Select(tag => tag.GetString()).ShouldBe([Definitions.Tags.Access], id);
            operation.GetProperty("responses").EnumerateObject().Select(response => response.Name).ShouldBe(statuses, ignoreOrder: true, customMessage: id);
            OperationAccess.StepUp.Contains(id).ShouldBe(id == Definitions.RouteIds.Access.ApproveWriteConsent, id);

            if (schema is not null)
            {
                Reference(operation, "200").ShouldBe($"#/components/schemas/{schema}", id);
            }

            foreach (var status in statuses.Except(["200", "204", "401"]))
            {
                Reference(operation, status).ShouldBe("#/components/schemas/ErrorResponse", $"{id} {status}");
            }
        }

        Operation(document, Definitions.RouteIds.Access.GetWriteConsents).GetProperty("responses").GetProperty("200").GetProperty("content")
            .GetProperty(Definitions.ContentTypes.Json).GetProperty("schema").GetProperty("items").GetProperty("$ref").GetString().ShouldBe("#/components/schemas/WriteConsent");

        foreach (var id in new[] { Definitions.RouteIds.Access.FindWriteConsentRequest, Definitions.RouteIds.Access.ApproveWriteConsent })
        {
            Operation(document, id).GetProperty("responses").GetProperty("404").GetProperty("description").GetString()!.ShouldContain($"({ErrorCodes.WriteConsentRequestNotFound})", Case.Sensitive, id);
        }

        // A consented write never creates a deleted annotation anew, so these three name the refusal.
        foreach (var id in new[] { Definitions.RouteIds.Annotations.SetAnnotation, Definitions.RouteIds.Annotations.SetAnnotations, Definitions.RouteIds.Annotations.SetAnnotationsSimple })
        {
            foreach (var operation in Operations(document, id))
            {
                Reference(operation, "409").ShouldBe("#/components/schemas/ErrorResponse", id);
                operation.GetProperty("responses").GetProperty("409").GetProperty("description").GetString()!.ShouldContain($"({ErrorCodes.AnnotationDeleted})", Case.Sensitive, id);
            }
        }

        var schemas = document.RootElement.GetProperty("components").GetProperty("schemas");
        string[] request = ["Code", "Organization", "Project", "ActorId", "ClientId", "ExpiresAt"];
        string[] consent = ["Id", "Organization", "Project", "ActorId", "ClientId", "GivenAt", "ExpiresAt"];
        PropertyNames(schemas, "WriteConsentRequest").ShouldBe(request, ignoreOrder: true);
        RequiredNames(schemas, "WriteConsentRequest").ShouldBe(request, ignoreOrder: true);
        PropertyNames(schemas, "WriteConsent").ShouldBe(consent, ignoreOrder: true);
        RequiredNames(schemas, "WriteConsent").ShouldBe(consent, ignoreOrder: true);
        PropertyNames(schemas, "WriteConsentStatus").ShouldBe(["Consent", "Request"], ignoreOrder: true);
        schemas.GetProperty("WriteConsentStatus").TryGetProperty("required", out _).ShouldBeFalse();
    }

    // A client reads the actions it can filter by in the document, because the parameter is a string there.
    [Fact]
    public async Task Document_TheActionOfTheAccessAudit_NamesEveryAction()
    {
        var json = await RenderAsync();
        using var document = JsonDocument.Parse(json);

        var description = Operation(document, Definitions.RouteIds.Access.GetAccessAudit).GetProperty("parameters").EnumerateArray()
            .Single(parameter => parameter.GetProperty("name").GetString() == Definitions.Parameters.Action)
            .GetProperty("description").GetString()!;

        description.ShouldBe($"Only this action ({string.Join(", ", Enum.GetNames<AccessAuditAction>())}).");
    }

    // The description of a project (424-78): its update and the caller's projects, under the Access tag, for users, with
    // the 403 of the document filter. The list carries the key, the role and the description, not the members.
    [Fact]
    public async Task Document_ProjectOperations_ArePublished()
    {
        var json = await RenderAsync();
        using var document = JsonDocument.Parse(json);

        var operations = document.RootElement.GetProperty("paths").EnumerateObject()
            .SelectMany(path => path.Value.EnumerateObject().Select(operation => (Path: path.Name, Method: operation.Name, Operation: operation.Value)))
            .Where(operation => operation.Operation.GetProperty("operationId").GetString() is Definitions.RouteIds.Access.UpdateAccessPoint or Definitions.RouteIds.Access.GetProjects)
            .ToList();

        operations.Select(operation => $"{operation.Method.ToUpperInvariant()} {operation.Path} {operation.Operation.GetProperty("operationId").GetString()}").ShouldBe(
            [
                "PUT /v1/access/points/{key} UpdateAccessPoint",
                "GET /v1/access/projects GetProjects",
            ],
            ignoreOrder: true);

        foreach (var (_, method, operation) in operations)
        {
            operation.GetProperty("tags").EnumerateArray().Select(tag => tag.GetString()).ShouldBe([Definitions.Tags.Access]);
            operation.GetProperty("security").GetArrayLength().ShouldBeGreaterThan(0);
            operation.GetProperty("responses").GetProperty("403").GetProperty("description").GetString()
                .ShouldBe(ForbiddenOf(Definitions.Descriptions.ResponseForbiddenUserOnly, method, operation.GetProperty("operationId").GetString()!));
        }

        var update = Operation(document, Definitions.RouteIds.Access.UpdateAccessPoint);
        update.GetProperty("responses").EnumerateObject().Select(response => response.Name).ShouldBe(["200", "400", "401", "403", "404", "409", "500"], ignoreOrder: true);
        update.GetProperty("responses").GetProperty("200").GetProperty("content").GetProperty(Definitions.ContentTypes.Json)
            .GetProperty("schema").GetProperty("$ref").GetString().ShouldBe("#/components/schemas/AccessPoint");

        var projects = Operation(document, Definitions.RouteIds.Access.GetProjects);
        projects.GetProperty("responses").EnumerateObject().Select(response => response.Name).ShouldBe(["200", "401", "403", "404", "500"], ignoreOrder: true);
        var list = projects.GetProperty("responses").GetProperty("200").GetProperty("content").GetProperty(Definitions.ContentTypes.Json).GetProperty("schema");
        list.GetProperty("type").GetString().ShouldBe("array");
        list.GetProperty("items").GetProperty("$ref").GetString().ShouldBe("#/components/schemas/ProjectSummary");

        var schemas = document.RootElement.GetProperty("components").GetProperty("schemas");
        PropertyNames(schemas, "ProjectSummary").ShouldBe(["Key", "Role", "Description", "Settings"], ignoreOrder: true);
        PropertyNames(schemas, "AccessPointUpdate").ShouldBe(["Description"]);
        PropertyNames(schemas, "AccessPoint").ShouldContain("Description");
        PropertyNames(schemas, "AccessPoint").ShouldContain("Settings");
        schemas.GetProperty("ProjectSummary").GetProperty("properties").GetProperty("Settings").GetProperty("$ref").GetString().ShouldBe("#/components/schemas/ProjectSettings");
        PropertyNames(schemas, "AccessPointCreate").ShouldContain("ProjectDescription");
        PropertyNames(schemas, "AccountCreate").ShouldContain("ProjectDescription");
    }

    // The type of an organization (424-458): its change, for Owners and never through an actor, and the members of the
    // models that carry it.
    [Fact]
    public async Task Document_OrganizationType_IsPublished()
    {
        var json = await RenderAsync();
        using var document = JsonDocument.Parse(json);

        var set = PathOperation(document, Definitions.RouteIds.Access.SetOrganizationType);
        $"{set.Method.ToUpperInvariant()} {set.Path}".ShouldBe("PUT /v1/access/points/{key}/type");
        set.Operation.GetProperty("responses").EnumerateObject().Select(response => response.Name).ShouldBe(["200", "400", "401", "403", "404", "409", "500"], ignoreOrder: true);
        Reference(set.Operation, "200").ShouldBe("#/components/schemas/AccessPoint");
        set.Operation.GetProperty("responses").GetProperty("403").GetProperty("description").GetString()!.ShouldContain($"(ErrorCode {ErrorCodes.ActorRestricted})", Case.Sensitive);

        var conflict = set.Operation.GetProperty("responses").GetProperty("409").GetProperty("description").GetString()!;
        conflict.ShouldContain($"({ErrorCodes.BusinessAccountRequired})", Case.Sensitive);
        conflict.ShouldContain($"({ErrorCodes.OrganizationTypeChangeRefused})", Case.Sensitive);
        conflict.ShouldContain($"({ErrorCodes.Conflict})", Case.Sensitive);

        var create = Operation(document, Definitions.RouteIds.Access.CreateAccessPoint).GetProperty("responses").GetProperty("409").GetProperty("description").GetString()!;
        create.ShouldContain($"({ErrorCodes.AccessPointExists})", Case.Sensitive);
        create.ShouldContain($"({ErrorCodes.ProjectDeleted};", Case.Sensitive);
        create.ShouldContain($"({ErrorCodes.PersonalOrganizationExists})", Case.Sensitive);
        create.ShouldContain($"({ErrorCodes.BusinessAccountRequired})", Case.Sensitive);

        var schemas = document.RootElement.GetProperty("components").GetProperty("schemas");
        PropertyNames(schemas, "OrganizationTypeUpdate").ShouldBe(["Type"]);
        PropertyNames(schemas, "AccessPoint").ShouldContain("Type");
        PropertyNames(schemas, "AccessPointCreate").ShouldContain("OrganizationType");
        PropertyNames(schemas, "AccountCreate").ShouldContain("OrganizationType");
    }

    // The state of each feature (424-458). The states and the names are texts, so a later one breaks no client.
    [Fact]
    public async Task Document_OrganizationFeatures_ArePublished()
    {
        var json = await RenderAsync();
        using var document = JsonDocument.Parse(json);

        var get = PathOperation(document, Definitions.RouteIds.Access.GetOrganizationFeatures);
        $"{get.Method.ToUpperInvariant()} {get.Path}".ShouldBe("GET /v1/access/points/{key}/features");
        get.Operation.GetProperty("responses").EnumerateObject().Select(response => response.Name).ShouldBe(["200", "401", "403", "404", "500"], ignoreOrder: true);
        Reference(get.Operation, "200").ShouldBe("#/components/schemas/OrganizationFeatures");

        var schemas = document.RootElement.GetProperty("components").GetProperty("schemas");
        PropertyNames(schemas, "OrganizationFeatures").ShouldBe(["Organization", "Type", "Plan", "Features", "MachineCredentialKinds", "SecretProtections"], ignoreOrder: true);
        PropertyNames(schemas, "OrganizationPlanState").ShouldBe(["State", "Name", "Title", "ExpiresAt"], ignoreOrder: true);
        PropertyNames(schemas, "FeatureState").ShouldBe(["Name", "State", "IsAddOn", "ExpiresAt", "WorksUntil"], ignoreOrder: true);
        schemas.GetProperty("FeatureState").GetProperty("properties").GetProperty("State").TryGetProperty("enum", out _).ShouldBeFalse();
    }

    // The exhibition (424-267): what it is and the caller's join of it, under the Access tag, for users only. The join
    // takes an optional body, the versions of the agreements (424-279), and answers 400 for a body that is not them.
    // Both answer 404 without a body in a deployment without an exhibition, and the join 409 when the project kept
    // changing or the versions are outdated. Organization and Project are required, so the generated types have them
    // without "?".
    [Fact]
    public async Task Document_ExhibitionOperations_ArePublished()
    {
        var json = await RenderAsync();
        using var document = JsonDocument.Parse(json);

        var operations = document.RootElement.GetProperty("paths").EnumerateObject()
            .SelectMany(path => path.Value.EnumerateObject().Select(operation => (Path: path.Name, Method: operation.Name, Operation: operation.Value)))
            .Where(operation => operation.Operation.GetProperty("operationId").GetString() is Definitions.RouteIds.Access.GetExhibition or Definitions.RouteIds.Access.JoinExhibition)
            .ToList();

        operations.Select(operation => $"{operation.Method.ToUpperInvariant()} {operation.Path} {operation.Operation.GetProperty("operationId").GetString()}").ShouldBe(
            [
                "GET /v1/access/exhibition GetExhibition",
                "POST /v1/access/exhibition/join JoinExhibition",
            ],
            ignoreOrder: true);

        foreach (var (_, method, operation) in operations)
        {
            operation.GetProperty("tags").EnumerateArray().Select(tag => tag.GetString()).ShouldBe([Definitions.Tags.Access]);
            operation.GetProperty("security").GetArrayLength().ShouldBeGreaterThan(0);
            operation.TryGetProperty("parameters", out _).ShouldBeFalse();
            operation.GetProperty("responses").GetProperty("401").GetProperty("description").GetString().ShouldBe(Definitions.Descriptions.ResponseUnauthorizedUserOnly);
            operation.GetProperty("responses").GetProperty("403").GetProperty("description").GetString()
                .ShouldBe(ForbiddenOf(Definitions.Descriptions.ResponseForbiddenUserOnly, method, operation.GetProperty("operationId").GetString()!));
            operation.GetProperty("responses").GetProperty("404").TryGetProperty("content", out _).ShouldBeFalse("the 404 has no body");
        }

        var exhibition = Operation(document, Definitions.RouteIds.Access.GetExhibition);
        exhibition.TryGetProperty("requestBody", out _).ShouldBeFalse();
        exhibition.GetProperty("responses").EnumerateObject().Select(response => response.Name).ShouldBe(["200", "401", "403", "404", "500"], ignoreOrder: true);
        Reference(exhibition, "200").ShouldBe("#/components/schemas/Exhibition");

        var join = Operation(document, Definitions.RouteIds.Access.JoinExhibition);
        join.GetProperty("requestBody").TryGetProperty("required", out _).ShouldBeFalse("the body is optional");
        join.GetProperty("responses").EnumerateObject().Select(response => response.Name).ShouldBe(["200", "400", "401", "403", "404", "409", "500"], ignoreOrder: true);
        Reference(join, "200").ShouldBe("#/components/schemas/Account");
        Reference(join, "400").ShouldBe("#/components/schemas/ErrorResponse");
        Reference(join, "409").ShouldBe("#/components/schemas/ErrorResponse");
        var conflict = join.GetProperty("responses").GetProperty("409").GetProperty("description").GetString()!;
        conflict.ShouldContain($"({ErrorCodes.Conflict})", Case.Sensitive);
        conflict.ShouldContain($"({ErrorCodes.AgreementVersionsOutdated})", Case.Sensitive);

        var schemas = document.RootElement.GetProperty("components").GetProperty("schemas");
        PropertyNames(schemas, "Exhibition").ShouldBe(["Organization", "Project", "Description"], ignoreOrder: true);
        RequiredNames(schemas, "Exhibition").ShouldBe(["Organization", "Project"], ignoreOrder: true);
    }

    // The agreements (424-279): the current documents and the acceptance of an existing account, under the Access tag, for
    // users only. The record is on the account, and the creation of an account documents the refusal of outdated
    // versions. The members a client needs are required, so the generated types have them without "?". The capacity and
    // the age (424-357): a private person's acceptance has no DPA version, so it is no longer required, SignedUpAs is;
    // the routes name SignUpIncomplete and BusinessToConsumerRefused.
    [Fact]
    public async Task Document_AgreementOperations_ArePublished()
    {
        var json = await RenderAsync();
        using var document = JsonDocument.Parse(json);

        var get = PathOperation(document, Definitions.RouteIds.Access.GetAgreements);
        var accept = PathOperation(document, Definitions.RouteIds.Access.AcceptAgreements);

        new[] { get, accept }.Select(operation => $"{operation.Method.ToUpperInvariant()} {operation.Path}").ShouldBe(
        [
            "GET /v1/access/agreements",
            "POST /v1/access/account/agreements",
        ]);

        foreach (var (_, method, operation) in new[] { get, accept })
        {
            operation.GetProperty("tags").EnumerateArray().Select(tag => tag.GetString()).ShouldBe([Definitions.Tags.Access]);
            operation.GetProperty("security").GetArrayLength().ShouldBeGreaterThan(0);
            operation.TryGetProperty("parameters", out _).ShouldBeFalse();
            operation.GetProperty("responses").GetProperty("401").GetProperty("description").GetString().ShouldBe(Definitions.Descriptions.ResponseUnauthorizedUserOnly);
            operation.GetProperty("responses").GetProperty("403").GetProperty("description").GetString()!
                .ShouldStartWith(Definitions.Descriptions.ResponseForbiddenUserOnly, Case.Sensitive);
        }

        get.Operation.TryGetProperty("requestBody", out _).ShouldBeFalse();
        get.Operation.GetProperty("responses").EnumerateObject().Select(response => response.Name).ShouldBe(["200", "401", "403", "404", "500"], ignoreOrder: true);
        get.Operation.GetProperty("responses").GetProperty("404").TryGetProperty("content", out _).ShouldBeFalse("the 404 has no body");
        Reference(get.Operation, "200").ShouldBe("#/components/schemas/CurrentAgreements");

        accept.Operation.GetProperty("responses").EnumerateObject().Select(response => response.Name).ShouldBe(["200", "400", "401", "403", "404", "409", "500"], ignoreOrder: true);
        Reference(accept.Operation, "200").ShouldBe("#/components/schemas/Account");
        Reference(accept.Operation, "404").ShouldBe("#/components/schemas/ErrorResponse");
        Reference(accept.Operation, "409").ShouldBe("#/components/schemas/ErrorResponse");
        var accepted = accept.Operation.GetProperty("responses").GetProperty("409").GetProperty("description").GetString()!;
        accepted.ShouldContain($"({ErrorCodes.AgreementVersionsOutdated})", Case.Sensitive);
        accepted.ShouldContain($"({ErrorCodes.BusinessToConsumerRefused})", Case.Sensitive);
        accepted.ShouldContain($"({ErrorCodes.Conflict})", Case.Sensitive);
        accept.Operation.GetProperty("responses").GetProperty("400").GetProperty("description").GetString()!.ShouldContain($"({ErrorCodes.SignUpIncomplete})", Case.Sensitive);
        accept.Operation.GetProperty("responses").GetProperty("403").GetProperty("description").GetString()!.ShouldContain(ErrorCodes.ActorRestricted, Case.Sensitive);

        // The 400 of the creation stays without a body: the existing account's 400 has none, and a typed body would
        // break the NSwag client on it. The description names the code that a body carries.
        var create = Operation(document, Definitions.RouteIds.Access.CreateAccount);
        Reference(create, "409").ShouldBe("#/components/schemas/ErrorResponse");
        var created = create.GetProperty("responses").GetProperty("409").GetProperty("description").GetString()!;
        created.ShouldContain($"({ErrorCodes.AgreementVersionsOutdated})", Case.Sensitive);
        created.ShouldContain($"({ErrorCodes.AccountExists})", Case.Sensitive);
        create.GetProperty("responses").GetProperty("400").TryGetProperty("content", out _).ShouldBeFalse("the 400 has no body in the document");
        create.GetProperty("responses").GetProperty("400").GetProperty("description").GetString()!.ShouldContain($"({ErrorCodes.SignUpIncomplete})", Case.Sensitive);

        var join = Operation(document, Definitions.RouteIds.Access.JoinExhibition);
        join.GetProperty("responses").GetProperty("400").GetProperty("description").GetString()!.ShouldContain($"({ErrorCodes.SignUpIncomplete})", Case.Sensitive);

        var schemas = document.RootElement.GetProperty("components").GetProperty("schemas");
        PropertyNames(schemas, "CurrentAgreements").ShouldBe(["CustomerLicense", "DataProcessing", "PrivacyPolicyUrl"], ignoreOrder: true);
        RequiredNames(schemas, "CurrentAgreements").ShouldBe(["CustomerLicense", "DataProcessing"], ignoreOrder: true);
        PropertyNames(schemas, "AgreementDocument").ShouldBe(["Version", "Url", "EffectiveFrom"], ignoreOrder: true);
        RequiredNames(schemas, "AgreementDocument").ShouldBe(["Version", "Url"], ignoreOrder: true);
        schemas.TryGetProperty("AgreementVersions", out _).ShouldBeFalse("renamed to AgreementAcceptanceRequest");
        PropertyNames(schemas, "AgreementAcceptanceRequest").ShouldBe(["CustomerLicenseVersion", "DataProcessingVersion", "SignedUpAs", "AgeConfirmed"], ignoreOrder: true);
        schemas.GetProperty("AgreementAcceptanceRequest").TryGetProperty("required", out _).ShouldBeFalse();
        PropertyNames(schemas, "AgreementAcceptance").ShouldBe(["CustomerLicenseVersion", "DataProcessingVersion", "AcceptedAt", "Path", "SignedUpAs", "AgeConfirmed"], ignoreOrder: true);
        RequiredNames(schemas, "AgreementAcceptance").ShouldBe(["CustomerLicenseVersion", "AcceptedAt", "Path", "SignedUpAs"], ignoreOrder: true);
        PropertyNames(schemas, "Account").ShouldContain("Agreements");
        PropertyNames(schemas, "Account").ShouldContain("SignedUpAs");
        var accountRequired = schemas.GetProperty("Account").TryGetProperty("required", out var required)
            ? required.EnumerateArray().Select(name => name.GetString()).ToList()
            : [];
        accountRequired.ShouldNotContain("SignedUpAs", "null for an account that accepted nothing");
        schemas.GetProperty("Account").GetProperty("properties").GetProperty("Agreements").GetProperty("items").GetProperty("$ref").GetString()
            .ShouldBe("#/components/schemas/AgreementAcceptance");
        PropertyNames(schemas, "AccountCreate").ShouldBe(["Organization", "Project", "ProjectDescription", "OrganizationType", "CustomerLicenseVersion", "DataProcessingVersion", "SignedUpAs", "AgeConfirmed"], ignoreOrder: true);
    }

    // The settings of a project (424-266): three operations of one path under the Access tag, so the C# SDK keeps them
    // on its access client; the ETag of the reads and writes, the conditions and the answers; the merge patch with every
    // member optional and nullable, and members that describe the catalog rather than repeat it as enums.
    // 424-241: every route with an organization answers 400 InvalidName for a name that is none, so every such operation
    // documents a 400 (its own, or the ErrorResponse of InvalidNameResponseDocumentFilter), except the token endpoint.
    [Fact]
    public async Task Document_EveryOperationOfAnOrganization_DocumentsBadRequest()
    {
        var json = await RenderAsync();
        using var document = JsonDocument.Parse(json);

        var missing = document.RootElement.GetProperty("paths").EnumerateObject()
            .Where(path => path.Name.Contains("{organization}", StringComparison.Ordinal))
            .SelectMany(path => path.Value.EnumerateObject().Select(operation => (Path: path.Name, Method: operation.Name, Operation: operation.Value)))
            .Where(entry => entry.Operation.TryGetProperty("operationId", out var id) && id.GetString() != Definitions.RouteIds.Access.ExchangeMachineToken)
            .Where(entry => !entry.Operation.GetProperty("responses").TryGetProperty("400", out _))
            .Select(entry => $"{entry.Method.ToUpperInvariant()} {entry.Path}")
            .ToList();

        missing.ShouldBeEmpty();
        Reference(PathOperation(document, Definitions.RouteIds.Views.GetViews).Operation, "400").ShouldBe("#/components/schemas/ErrorResponse");
    }

    [Fact]
    public async Task Document_ProjectSettingsOperations_ArePublished()
    {
        var json = await RenderAsync();
        using var document = JsonDocument.Parse(json);

        var get = PathOperation(document, Definitions.RouteIds.Access.GetProjectSettings);
        var put = PathOperation(document, Definitions.RouteIds.Access.SetProjectSettings);
        var patch = PathOperation(document, Definitions.RouteIds.Access.PatchProjectSettings);

        new[] { get, put, patch }.Select(operation => $"{operation.Method.ToUpperInvariant()} {operation.Path}").ShouldBe(
        [
            "GET /v1/{organization}/{project}/settings",
            "PUT /v1/{organization}/{project}/settings",
            "PATCH /v1/{organization}/{project}/settings",
        ]);

        foreach (var (_, _, operation) in new[] { get, put, patch })
        {
            operation.GetProperty("tags").EnumerateArray().Select(tag => tag.GetString()).ShouldBe([Definitions.Tags.Access]);
            Reference(operation, "200").ShouldBe("#/components/schemas/ProjectSettings");
            operation.GetProperty("responses").GetProperty("200").GetProperty("headers").TryGetProperty("ETag", out _).ShouldBeTrue();
        }

        ResponseNames(get.Operation).ShouldBe(["200", "304", "400", "401", "403", "404", "500"], ignoreOrder: true);
        ResponseNames(put.Operation).ShouldBe(["200", "400", "401", "403", "404", "409", "412", "413", "415", "500"], ignoreOrder: true);
        ResponseNames(patch.Operation).ShouldBe(["200", "400", "401", "403", "404", "409", "412", "413", "415", "500"], ignoreOrder: true);
        get.Operation.GetProperty("responses").GetProperty("304").GetProperty("headers").TryGetProperty("ETag", out _).ShouldBeTrue();
        HeaderParameters(get.Operation).ShouldBe([Definitions.Parameters.IfNoneMatch]);
        HeaderParameters(put.Operation).ShouldBe([Definitions.Parameters.IfMatch]);
        HeaderParameters(patch.Operation).ShouldBe([Definitions.Parameters.IfMatch]);

        put.Operation.GetProperty("requestBody").GetProperty("content").GetProperty(Definitions.ContentTypes.Json)
            .GetProperty("schema").GetProperty("$ref").GetString().ShouldBe("#/components/schemas/ProjectSettings");
        var patchContent = patch.Operation.GetProperty("requestBody").GetProperty("content");
        patchContent.EnumerateObject().Select(type => type.Name).ShouldBe([Definitions.ContentTypes.MergePatch]);
        patchContent.GetProperty(Definitions.ContentTypes.MergePatch).GetProperty("schema").GetProperty("$ref").GetString().ShouldBe("#/components/schemas/ProjectSettingsMergePatch");

        var schemas = document.RootElement.GetProperty("components").GetProperty("schemas");
        PropertyNames(schemas, nameof(ProjectSettings)).ShouldBe(["Types", "DefaultTimeZone", "DateFormat", "Version", "Modified"], ignoreOrder: true);
        PropertyNames(schemas, nameof(ProjectTypeAppearance)).ShouldBe(["Label", "Plural", "Color", "Icon"], ignoreOrder: true);

        // a type has its four members only, in a write and in a patch; Types stays a map of the type codes
        schemas.GetProperty(nameof(ProjectTypeAppearance)).GetProperty("additionalProperties").GetBoolean().ShouldBeFalse();
        schemas.GetProperty(ProjectSettingsDocumentFilter.AppearancePatchSchema).GetProperty("additionalProperties").GetBoolean().ShouldBeFalse();
        var appearance = schemas.GetProperty(nameof(ProjectTypeAppearance)).GetProperty("properties");
        appearance.GetProperty("Color").TryGetProperty("enum", out _).ShouldBeFalse();
        appearance.GetProperty("Color").GetProperty("description").GetString()!.ShouldContain("conformance/project-settings.json");
        schemas.GetProperty(nameof(ProjectSettings)).GetProperty("properties").GetProperty("Types")
            .GetProperty("additionalProperties").GetProperty("$ref").GetString().ShouldBe("#/components/schemas/ProjectTypeAppearance");

        var mergePatch = schemas.GetProperty("ProjectSettingsMergePatch");
        mergePatch.TryGetProperty("required", out _).ShouldBeFalse();
        PropertyNames(schemas, "ProjectSettingsMergePatch").ShouldBe(["Types", "DefaultTimeZone", "DateFormat"], ignoreOrder: true);

        foreach (var member in mergePatch.GetProperty("properties").EnumerateObject())
        {
            member.Value.GetProperty("nullable").GetBoolean().ShouldBeTrue(member.Name);
        }

        // a schema of its own, so NSwag names it (an inline one would be Anonymous)
        mergePatch.GetProperty("properties").GetProperty("Types").GetProperty("additionalProperties")
            .GetProperty("$ref").GetString().ShouldBe("#/components/schemas/" + ProjectSettingsDocumentFilter.AppearancePatchSchema);
        var type = schemas.GetProperty(ProjectSettingsDocumentFilter.AppearancePatchSchema);
        type.GetProperty("nullable").GetBoolean().ShouldBeTrue();
        mergePatch.GetProperty("properties").GetProperty("Types").GetProperty("additionalProperties").ValueKind.ShouldBe(JsonValueKind.Object);
        type.GetProperty("properties").EnumerateObject().Select(member => (member.Name, member.Value.GetProperty("nullable").GetBoolean()))
            .ShouldBe([("Label", true), ("Plural", true), ("Color", true), ("Icon", true)]);

        static List<string?> ResponseNames(JsonElement operation) => operation.GetProperty("responses").EnumerateObject().Select(response => (string?)response.Name).ToList();

        static List<string?> HeaderParameters(JsonElement operation) => operation.GetProperty("parameters").EnumerateArray()
            .Where(parameter => parameter.GetProperty("in").GetString() == "header")
            .Select(parameter => parameter.GetProperty("name").GetString())
            .ToList();
    }

    // Details are an object for some errors and an array for others (the problems of InvalidSettings): a schema without a
    // type, any JSON value, which NSwag maps to object and Orval to unknown.
    [Fact]
    public async Task Document_ErrorResponseDetails_AreAnyJsonValue()
    {
        var json = await RenderAsync();
        using var document = JsonDocument.Parse(json);

        var details = document.RootElement.GetProperty("components").GetProperty("schemas")
            .GetProperty(nameof(ErrorResponse)).GetProperty("properties").GetProperty(nameof(ErrorResponse.Details));

        details.EnumerateObject().Select(member => member.Name).ShouldBe(["description"]);
        details.GetProperty("description").GetString().ShouldBe(ErrorResponseDocumentFilter.DetailsDescription);
    }

    // These handlers read their JSON bodies themselves, not through [FromBody], so [OpenApiRequestBody] alone documents
    // them: each keeps its application/json body, its schema and its required flag, and the SDKs do not change. The
    // generator writes "required" only when it is true; ExportKeyValues sets Required = false and the others nothing.
    [Fact]
    public async Task Document_JsonRequestBodies_KeepTheirSchemaAndRequiredFlag()
    {
        var json = await RenderAsync();
        using var document = JsonDocument.Parse(json);

        var bodies = new (string OperationId, string Schema, bool Required)[]
        {
            (Definitions.RouteIds.Access.CreateAccount, Reference("AccountCreate"), false),
            (Definitions.RouteIds.Access.AcceptAgreements, Reference("AgreementAcceptanceRequest"), true),
            (Definitions.RouteIds.Access.JoinExhibition, Reference("AgreementAcceptanceRequest"), false),
            (Definitions.RouteIds.Access.RequestWriteConsent, Reference("WriteConsentTarget"), true),
            (Definitions.RouteIds.Access.FindWriteConsentRequest, Reference("WriteConsentLookup"), true),
            (Definitions.RouteIds.Access.ApproveWriteConsent, Reference("WriteConsentApproval"), true),
            (Definitions.RouteIds.Access.CreateAccessPoint, Reference("AccessPointCreate"), false),
            (Definitions.RouteIds.Access.UpdateAccessPoint, Reference("AccessPointUpdate"), false),
            (Definitions.RouteIds.Access.SetOrganizationType, Reference("OrganizationTypeUpdate"), true),
            (Definitions.RouteIds.Access.GrantUserAccess, Reference("Permission"), false),
            (Definitions.RouteIds.Access.RevokeUserAccess, Reference("Permission"), false),
            (Definitions.RouteIds.Access.CreateMachineAccess, Reference("MachineAccessCreate"), false),
            (Definitions.RouteIds.Access.SetMachineAuthentication, Reference("MachineAuthenticationPolicy"), false),
            (Definitions.RouteIds.Access.IssueSharedCertificate, Reference("SharedCertificateCreate"), false),
            (Definitions.RouteIds.Access.CreateInvitation, Reference("InvitationCreate"), false),
            (Definitions.RouteIds.Access.SetMemberRole, Reference("MemberRoleUpdate"), false),
            (Definitions.RouteIds.Views.CreateView, Reference("ViewCreate"), false),
            (Definitions.RouteIds.Views.UpdateView, Reference("ViewUpdate"), false),
            (Definitions.RouteIds.Access.SetProjectSettings, Reference("ProjectSettings"), true),
            (Definitions.RouteIds.KeyValues.SetKeyValue, Reference("KeyValueWrite"), true),
            (Definitions.RouteIds.KeyValues.RestoreKeyValues, Reference("KeyValueBulkRequest"), true),
            (Definitions.RouteIds.KeyValues.PurgeKeyValues, Reference("KeyValueBulkRequest"), true),
            (Definitions.RouteIds.KeyValues.ProtectKeyValues, Reference("KeyValueBulkRequest"), true),
            (Definitions.RouteIds.KeyValues.ExportKeyValues, Reference("KeyValueExportRequest"), false),
            (Definitions.RouteIds.KeyValues.ImportKeyValues, Reference("KeyValueDocument"), true),
            (Definitions.RouteIds.KeyValues.SetKeyValuePolicy, Reference("KeyValuePolicyUpdate"), true),
            (Definitions.RouteIds.KeyValues.RotateKeyValueKey, Reference("KeyValueRotateRequest"), true),
            (Definitions.RouteIds.KeyValues.AddRecipient, Reference("ClientEncryptionRecipientCreate"), true),
            (Definitions.RouteIds.KeyValues.UpdateRecipient, Reference("ClientEncryptionRecipientUpdate"), true),
            (Definitions.RouteIds.Annotations.SetAnnotations, $$"""{"type":"array","items":{{Reference("Annotation")}}}""", false),
            (Definitions.RouteIds.Annotations.SetAnnotationsSimple, """{"type":"array","items":{"type":"string"}}""", false),
            (Definitions.RouteIds.Annotations.FindDeletedAnnotations, Reference("AnnotationKeysRequest"), false),
            (Definitions.RouteIds.Annotations.RestoreAnnotations, Reference("AnnotationRestoreRequest"), false),
        };

        foreach (var (operationId, schema, required) in bodies)
        {
            var body = Operation(document, operationId).GetProperty("requestBody");
            var content = body.GetProperty("content");

            content.EnumerateObject().Select(type => type.Name).ShouldBe([Definitions.ContentTypes.Json], operationId);
            JsonSerializer.Serialize(content.GetProperty(Definitions.ContentTypes.Json).GetProperty("schema")).ShouldBe(schema, operationId);
            (body.TryGetProperty("required", out var flag) ? flag.GetRawText() : null).ShouldBe(required ? "true" : null, operationId);
        }

        static string Reference(string model) => $$"""{"$ref":"#/components/schemas/{{model}}"}""";
    }

    internal static async Task<string> RenderAsync()
    {
        // the same context the extension builds for the host, with the API's own options and filters
        var assembly = LoadApiAssembly();
        var options = new ApiOpenApiOptions();
        var context = new OpenApiHttpTriggerContext(options, new DefaultOpenApiHttpTriggerAuthorization(), new DefaultOpenApiCustomUIOptions(assembly));
        var document = context.Document
            .InitialiseDocument()
            .AddMetadata(options.Info)
            .AddServer(new LocalHostRequest(), "api", options)
            .AddNamingStrategy(options.NamingStrategy)
            .AddVisitors(context.GetVisitorCollection())
            .Build(assembly, options.OpenApiVersion)
            .ApplyDocumentFilters(context.GetDocumentFilterCollection());

        return await document.RenderAsync(OpenApiSpecVersion.OpenApi3_0, OpenApiFormat.Json);
    }

    // The 403 of a user operation that changes something: its description and the refusal of ReadOnly (spec 424-302).
    internal static string WithReadOnlyRefusal(string description)
    {
        return $"{description} {Definitions.Descriptions.ForbiddenActorReadOnly}";
    }

    // The 403 of a write a person can allow to a client app: the same refusal, with the write consent (424-335).
    internal static string WithConsentRefusal(string description)
    {
        return $"{description} {Definitions.Descriptions.ForbiddenActorNeedsConsent}";
    }

    // The 403 description of an operation, by its method as the document names it ("get", "post") and its operation id.
    internal static string ForbiddenOf(string description, string method, string operationId)
    {
        if (ActorRefusedOperations.All.Contains(operationId))
        {
            return $"{description} {Definitions.Descriptions.ForbiddenActorRefused}";
        }

        if (!IsRefusedUnderReadOnly(method, operationId))
        {
            return description;
        }

        return WriteConsentOperations.All.Contains(operationId) ? WithConsentRefusal(description) : WithReadOnlyRefusal(description);
    }

    // As ActorRestrictionMiddleware decides: every method but GET, HEAD and OPTIONS with ActorReadOnly, unless the operation
    // only reads, or no actor may call it (ActorRestricted).
    internal static bool IsRefusedUnderReadOnly(string method, string operationId)
    {
        return method is not ("get" or "head" or "options")
            && !ReadOnlyOperations.All.Contains(operationId)
            && !ActorRefusedOperations.All.Contains(operationId);
    }

    private static List<string> PropertyNames(JsonElement schemas, string schema)
    {
        return schemas.GetProperty(schema).GetProperty("properties").EnumerateObject().Select(property => property.Name).ToList();
    }

    private static List<string?> RequiredNames(JsonElement schemas, string schema)
    {
        return schemas.GetProperty(schema).GetProperty("required").EnumerateArray().Select(name => name.GetString()).ToList();
    }

    private static (string Path, string Method, JsonElement Operation) PathOperation(JsonDocument document, string operationId)
    {
        return document.RootElement.GetProperty("paths").EnumerateObject()
            .SelectMany(path => path.Value.EnumerateObject().Select(operation => (Path: path.Name, Method: operation.Name, Operation: operation.Value)))
            .Single(operation => operation.Operation.GetProperty("operationId").GetString() == operationId);
    }

    // The schema of a JSON response.
    private static string? Reference(JsonElement operation, string status)
    {
        return operation.GetProperty("responses").GetProperty(status).GetProperty("content").GetProperty(Definitions.ContentTypes.Json)
            .GetProperty("schema").GetProperty("$ref").GetString();
    }

    private static JsonElement Operation(JsonDocument document, string operationId)
    {
        return Operations(document, operationId).Single();
    }

    // One function can answer several methods (SetTemplate: POST and PUT), each with the same operation id.
    private static List<JsonElement> Operations(JsonDocument document, string operationId)
    {
        return document.RootElement.GetProperty("paths").EnumerateObject()
            .SelectMany(path => path.Value.EnumerateObject())
            .Select(operation => operation.Value)
            .Where(operation => operation.GetProperty("operationId").GetString() == operationId)
            .ToList();
    }

    // The requirement objects of an operation in order, each as its scheme names sorted and joined by "+"; empty without
    // security, and an empty string for a requirement object without a scheme.
    private static List<string> Requirements(JsonElement operation)
    {
        return operation.TryGetProperty("security", out var security)
            ? security.EnumerateArray()
                .Select(requirement => string.Join("+", requirement.EnumerateObject().Select(scheme => scheme.Name).Order(StringComparer.Ordinal)))
                .ToList()
            : [];
    }

    // The machine scope strings a description names; none of them is a part of another.
    private static List<string> NamedScopes(string description)
    {
        return MachineScopes.ToScopeStrings(MachineScopes.All).Where(scope => description.Contains(scope, StringComparison.Ordinal)).ToList();
    }

    // The operation ids of the HTTP functions with a mark.
    private static List<string> OperationsMarked<TMark>()
        where TMark : Attribute
    {
        return ApiFunctions.All
            .Where(function => function.Value.IsDefined(typeof(TMark), inherit: false))
            .Select(function => function.Value.GetCustomAttribute<OpenApiOperationAttribute>()?.OperationId ?? $"no operation: {function.Key}")
            .ToList();
    }

    // The operations machines call, by the table of spec 7.5: the 403 each documents and the machine scopes it names,
    // with the secrets scopes of the key/value routes and the per-kind scopes of the view transfer.
    private static Dictionary<string, (string Forbidden, string[] Scopes)> MachineOperations()
    {
        var annotationRead = (Definitions.Descriptions.ResponseForbiddenAnnotationRead, new[] { Scopes.Annotation.Read });
        var annotationManage = (Definitions.Descriptions.ResponseForbiddenManagementAnnotationManage, new[] { Scopes.Annotation.Write, Scopes.Annotation.Manage });
        var configurationRead = (Definitions.Descriptions.ResponseForbiddenConfigurationRead, new[] { Scopes.Configuration.Read });
        var configurationWrite = (Definitions.Descriptions.ResponseForbiddenConfigurationWrite, new[] { Scopes.Configuration.Write });
        var schemaWrite = (Definitions.Descriptions.ResponseForbiddenManagementSchemaWrite, new[] { Scopes.Configuration.Write, Scopes.Schema.Write });
        var templateWrite = (Definitions.Descriptions.ResponseForbiddenManagementTemplateWrite, new[] { Scopes.Configuration.Write, Scopes.Template.Write });
        var secretRead = (Definitions.Descriptions.ResponseMtlsRequiredConfigurationRead, new[] { Scopes.Configuration.Read, Scopes.Secrets.Read });
        var export = (Definitions.Descriptions.ResponseTransferForbiddenExport, new[] { Scopes.Configuration.Transfer, Scopes.Annotation.Read, Scopes.Configuration.Read });
        var import = (Definitions.Descriptions.ResponseTransferForbiddenImport, new[] { Scopes.Configuration.Transfer, Scopes.Annotation.Write, Scopes.Annotation.Manage, Scopes.Configuration.Write, Scopes.Schema.Write, Scopes.Template.Write });

        return new Dictionary<string, (string Forbidden, string[] Scopes)>
        {
            [Definitions.RouteIds.Annotations.GetAnnotations] = annotationRead,
            [Definitions.RouteIds.Annotations.GetAnnotation] = annotationRead,
            [Definitions.RouteIds.Annotations.GetDescendants] = annotationRead,
            [Definitions.RouteIds.Annotations.GetResponsibilities] = annotationRead,
            [Definitions.RouteIds.Annotations.GetSubjects] = annotationRead,
            [Definitions.RouteIds.Annotations.GetUsages] = annotationRead,
            [Definitions.RouteIds.Annotations.GetContexts] = annotationRead,
            [Definitions.RouteIds.Annotations.GetExecutions] = annotationRead,
            [Definitions.RouteIds.Annotations.GetUnits] = annotationRead,
            [Definitions.RouteIds.Annotations.GetUnitsOfExecution] = annotationRead,
            [Definitions.RouteIds.Annotations.GetDeletedAnnotations] = annotationRead,
            [Definitions.RouteIds.Annotations.GetDeletedAnnotation] = annotationRead,
            [Definitions.RouteIds.Annotations.FindDeletedAnnotations] = annotationRead,
            [Definitions.RouteIds.Annotations.GetAnnotationHistory] = annotationRead,
            [Definitions.RouteIds.Annotations.SetAnnotation] = (Definitions.Descriptions.ResponseForbiddenAnnotationWrite, [Scopes.Annotation.Write]),
            [Definitions.RouteIds.Annotations.PatchAnnotation] = (Definitions.Descriptions.ResponseForbiddenAnnotationWrite, [Scopes.Annotation.Write]),
            [Definitions.RouteIds.Annotations.SetAnnotations] = annotationManage,
            [Definitions.RouteIds.Annotations.SetAnnotationsSimple] = annotationManage,
            [Definitions.RouteIds.Annotations.DeleteAnnotation] = annotationManage,
            [Definitions.RouteIds.Annotations.RestoreAnnotations] = annotationManage,
            [Definitions.RouteIds.Configuration.GetConfigurations] = configurationRead,
            [Definitions.RouteIds.Configuration.GetConfiguration] = configurationRead,
            [Definitions.RouteIds.Configuration.GetResolvedConfiguration] = configurationRead,
            [Definitions.RouteIds.Configuration.GetConfigurationVersions] = configurationRead,
            [Definitions.RouteIds.Configuration.GetConfigurationVersion] = configurationRead,
            [Definitions.RouteIds.Configuration.GetConfigurationVersionDiff] = configurationRead,
            [Definitions.RouteIds.Configuration.GetConfigurationVersionDiffCustom] = configurationRead,
            [Definitions.RouteIds.Configuration.GetConfigurationViewDiff] = configurationRead,
            [Definitions.RouteIds.Configuration.GetConfigurationComposition] = configurationRead,
            [Definitions.RouteIds.Configuration.SetConfiguration] = configurationWrite,
            [Definitions.RouteIds.Configuration.PatchConfiguration] = configurationWrite,
            [Definitions.RouteIds.Configuration.DeleteConfiguration] = configurationWrite,
            [Definitions.RouteIds.Configuration.RestoreConfigurationVersion] = configurationWrite,
            [Definitions.RouteIds.ConfigurationSchema.GetConfigurationSchemas] = configurationRead,
            [Definitions.RouteIds.ConfigurationSchema.GetConfigurationSchema] = configurationRead,
            [Definitions.RouteIds.ConfigurationSchema.GetAnnotationSchema] = configurationRead,
            [Definitions.RouteIds.ConfigurationSchema.GetDescendantTypeSchema] = configurationRead,
            [Definitions.RouteIds.ConfigurationSchema.GetCombinedConfigurationSchema] = configurationRead,
            [Definitions.RouteIds.ConfigurationSchema.GetSchemaVersions] = configurationRead,
            [Definitions.RouteIds.ConfigurationSchema.GetSchemaVersion] = configurationRead,
            [Definitions.RouteIds.ConfigurationSchema.GetSchemaVersionDiff] = configurationRead,
            [Definitions.RouteIds.ConfigurationSchema.GetSchemaVersionDiffCustom] = configurationRead,
            [Definitions.RouteIds.ConfigurationSchema.GetAnnotationSchemaVersions] = configurationRead,
            [Definitions.RouteIds.ConfigurationSchema.GetAnnotationSchemaVersion] = configurationRead,
            [Definitions.RouteIds.ConfigurationSchema.GetAnnotationSchemaVersionDiff] = configurationRead,
            [Definitions.RouteIds.ConfigurationSchema.GetAnnotationSchemaVersionDiffCustom] = configurationRead,
            [Definitions.RouteIds.ConfigurationSchema.GetDescendantTypeSchemaVersions] = configurationRead,
            [Definitions.RouteIds.ConfigurationSchema.GetDescendantTypeSchemaVersion] = configurationRead,
            [Definitions.RouteIds.ConfigurationSchema.GetDescendantTypeSchemaVersionDiff] = configurationRead,
            [Definitions.RouteIds.ConfigurationSchema.GetDescendantTypeSchemaVersionDiffCustom] = configurationRead,
            [Definitions.RouteIds.ConfigurationSchema.SetConfigurationSchema] = schemaWrite,
            [Definitions.RouteIds.ConfigurationSchema.DeleteConfigurationSchema] = schemaWrite,
            [Definitions.RouteIds.ConfigurationSchema.SetAnnotationSchema] = schemaWrite,
            [Definitions.RouteIds.ConfigurationSchema.DeleteAnnotationSchema] = schemaWrite,
            [Definitions.RouteIds.ConfigurationSchema.SetDescendantTypeSchema] = schemaWrite,
            [Definitions.RouteIds.ConfigurationSchema.DeleteDescendantTypeSchema] = schemaWrite,
            [Definitions.RouteIds.ConfigurationSchema.RestoreSchemaVersion] = schemaWrite,
            [Definitions.RouteIds.ConfigurationSchema.RestoreAnnotationSchemaVersion] = schemaWrite,
            [Definitions.RouteIds.ConfigurationSchema.RestoreDescendantTypeSchemaVersion] = schemaWrite,
            [Definitions.RouteIds.Template.GetTemplates] = configurationRead,
            [Definitions.RouteIds.Template.GetTemplate] = configurationRead,
            [Definitions.RouteIds.Template.GetTemplateVersions] = configurationRead,
            [Definitions.RouteIds.Template.GetTemplateVersion] = configurationRead,
            [Definitions.RouteIds.Template.GetTemplateVersionDiff] = configurationRead,
            [Definitions.RouteIds.Template.GetTemplateVersionDiffCustom] = configurationRead,
            [Definitions.RouteIds.Template.SetTemplate] = templateWrite,
            [Definitions.RouteIds.Template.PatchTemplate] = templateWrite,
            [Definitions.RouteIds.Template.DeleteTemplate] = templateWrite,
            [Definitions.RouteIds.Template.RestoreTemplateVersion] = templateWrite,
            [Definitions.RouteIds.Bindings.GetBindingCatalog] = (Definitions.Descriptions.ResponseForbiddenBindingCatalog, [Scopes.Configuration.Read]),
            [Definitions.RouteIds.Views.GetViews] = (Definitions.Descriptions.ResponseForbiddenViews, [Scopes.Annotation.Read, Scopes.Configuration.Read]),
            [Definitions.RouteIds.Access.GetProjectSettings] = (Definitions.Descriptions.ResponseForbiddenProjectSettings, [Scopes.Annotation.Read, Scopes.Configuration.Read]),
            [Definitions.RouteIds.KeyValues.GetKeyValues] = configurationRead,
            [Definitions.RouteIds.KeyValues.GetKeyValue] = secretRead,
            [Definitions.RouteIds.KeyValues.GetKeyValueVersions] = configurationRead,
            [Definitions.RouteIds.KeyValues.GetKeyValueVersion] = secretRead,
            [Definitions.RouteIds.KeyValues.GetKeyValueVersionDiff] = secretRead,
            [Definitions.RouteIds.KeyValues.GetKeyValueVersionDiffCustom] = secretRead,
            [Definitions.RouteIds.KeyValues.GetKeyValuePolicy] = configurationRead,
            [Definitions.RouteIds.KeyValues.GetRecipients] = configurationRead,
            [Definitions.RouteIds.KeyValues.SetKeyValue] = (Definitions.Descriptions.ResponseMtlsRequiredConfigurationWrite, [Scopes.Configuration.Write, Scopes.Secrets.Write]),
            [Definitions.RouteIds.KeyValues.DeleteKeyValue] = (Definitions.Descriptions.ResponseMtlsRequiredDeleteKeyValue, [Scopes.Configuration.Write, Scopes.Secrets.Write]),
            [Definitions.RouteIds.KeyValues.RestoreKeyValues] = (Definitions.Descriptions.ResponseForbiddenManagementKeyValueManage, [Scopes.Configuration.Write, Scopes.KeyValue.Manage, Scopes.Secrets.Write]),
            [Definitions.RouteIds.KeyValues.ProtectKeyValues] = (Definitions.Descriptions.ResponseMtlsRequiredKeyValueManage, [Scopes.Configuration.Write, Scopes.KeyValue.Manage, Scopes.Secrets.Write]),
            [Definitions.RouteIds.KeyValues.ExportKeyValues] = (Definitions.Descriptions.ResponseMtlsRequiredKeyValueExport, [Scopes.Configuration.Read, Scopes.Configuration.Transfer, Scopes.Secrets.Read]),
            [Definitions.RouteIds.KeyValues.ImportKeyValues] = (Definitions.Descriptions.ResponseMtlsRequiredKeyValueImport, [Scopes.Configuration.Write, Scopes.Configuration.Transfer, Scopes.Secrets.Write]),
            [Definitions.RouteIds.Transfers.StartViewExport] = export,
            [Definitions.RouteIds.Transfers.GetViewExport] = export,
            [Definitions.RouteIds.Transfers.GetViewExportArchive] = export,
            [Definitions.RouteIds.Transfers.StartViewImport] = import,
            [Definitions.RouteIds.Transfers.GetViewImport] = import,
        };
    }

    // The extension looks for functions in every assembly next to the one it renders, as the host does in its bin folder.
    // Next to the test copy sit the test platform assemblies, whose types do not load, so the copy in the API project's own
    // output is rendered instead; it is loaded apart, and everything it references resolves to the assemblies already loaded.
    private static Assembly LoadApiAssembly()
    {
        var testCopy = typeof(AccessHttp).Assembly;
        var path = Environment.GetEnvironmentVariable(AssemblyVariable);

        if (string.IsNullOrWhiteSpace(path))
        {
            // <project>/test/bin/<configuration>/<framework>/ -> <project>/src/bin/<configuration>/<framework>/
            var testOutput = new DirectoryInfo(Path.GetDirectoryName(testCopy.Location)!);
            var project = testOutput.Parent!.Parent!.Parent!.Parent!;
            path = Path.Combine(project.FullName, "src", "bin", testOutput.Parent.Name, testOutput.Name, Path.GetFileName(testCopy.Location));
        }

        File.Exists(path).ShouldBeTrue($"The API assembly to render was not found at {path}; set {AssemblyVariable}.");
        return new AssemblyLoadContext("storyteller-openapi").LoadFromAssemblyPath(path);
    }

    // The request the host would see from a local developer: http://localhost:7071/api.
    private sealed class LocalHostRequest : IHttpRequestDataObject
    {
        public string Scheme => "http";

        public HostString Host => new("localhost", 7071);

        public IQueryCollection Query => new QueryCollection();

        public IHeaderDictionary Headers => new HeaderDictionary();

        public Stream Body => Stream.Null;
    }
}
