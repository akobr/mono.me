using System.Reflection;

using _42.Platform.Storyteller.Api.OpenApi.Filters;
using _42.Platform.Storyteller.Api.Security;

using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.WebJobs.Extensions.OpenApi.Core.Attributes;
using Microsoft.OpenApi.Models;

namespace _42.Platform.Storyteller.Api.Functions.UnitTests;

// The 400 InvalidName of RouteNameMiddleware (424-241) is documented on every operation with an organization in its path.
public class InvalidNameResponseDocumentFilterTests
{
    private const string OrganizationPath = "/v1/{organization}/{project}/views";

    [Fact]
    public void Apply_OperationOfAnOrganization_AddsBadRequestWithErrorResponse()
    {
        var operation = new OpenApiOperation { OperationId = "GetViews" };

        new InvalidNameResponseDocumentFilter().Apply(null!, Document(OrganizationPath, operation));

        var response = operation.Responses["400"];
        response.Description.ShouldBe(Definitions.Descriptions.ResponseInvalidName);
        response.Content[Definitions.ContentTypes.Json].Schema.Reference.Id.ShouldBe("ErrorResponse");
    }

    [Fact]
    public void Apply_ExistingBadRequest_IsKept()
    {
        var existing = new OpenApiResponse { Description = "custom" };
        var operation = new OpenApiOperation { OperationId = "SetKeyValue", Responses = { ["400"] = existing } };

        new InvalidNameResponseDocumentFilter().Apply(null!, Document(OrganizationPath, operation));

        operation.Responses["400"].ShouldBeSameAs(existing);
    }

    [Fact]
    public void Apply_OperationWithoutAnOrganization_LeavesResponses()
    {
        var operation = new OpenApiOperation { OperationId = "GetCertificateAuthority" };

        new InvalidNameResponseDocumentFilter().Apply(null!, Document("/v1/access/certificate-authority", operation));

        operation.Responses.ContainsKey("400").ShouldBeFalse();
    }

    // The token endpoint answers OAuth errors (invalid_request) and is not checked by RouteNameMiddleware.
    [Fact]
    public void Apply_MachineTokenEndpoint_LeavesResponses()
    {
        var operation = new OpenApiOperation { OperationId = Definitions.RouteIds.Access.ExchangeMachineToken };

        new InvalidNameResponseDocumentFilter().Apply(null!, Document("/v1/{organization}/{project}/access/token", operation));

        operation.Responses.ContainsKey("400").ShouldBeFalse();
    }

    // The skipped operations are exactly those of the functions RouteNameMiddleware does not check.
    [Fact]
    public void ExemptOperations_AreTheOperationsOfTheExemptFunctions()
    {
        var operations = typeof(RouteNames).Assembly.GetTypes()
            .SelectMany(type => type.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.DeclaredOnly))
            .Where(method => method.GetCustomAttribute<FunctionAttribute>() is { } function && RouteNames.Exempt.Contains(function.Name))
            .Select(method => method.GetCustomAttribute<OpenApiOperationAttribute>()!.OperationId)
            .ToHashSet();

        operations.ShouldBe(InvalidNameResponseDocumentFilter.ExemptOperations, ignoreOrder: true);
    }

    private static OpenApiDocument Document(string path, OpenApiOperation operation)
    {
        return new OpenApiDocument
        {
            Paths = new OpenApiPaths
            {
                [path] = new OpenApiPathItem
                {
                    Operations = { [OperationType.Get] = operation },
                },
            },
        };
    }
}
