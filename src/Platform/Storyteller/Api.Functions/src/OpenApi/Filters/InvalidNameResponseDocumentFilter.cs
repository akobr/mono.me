using System.Collections.Frozen;

using _42.Platform.Storyteller.Api.Security;

using Microsoft.Azure.WebJobs.Extensions.OpenApi.Core.Abstractions;
using Microsoft.OpenApi.Models;

namespace _42.Platform.Storyteller.Api.OpenApi.Filters;

/// <summary>
/// Documents <c>400 Bad Request</c> with an <c>ErrorResponse</c> on every operation whose path names an organization.
/// <para>
/// <c>RouteNameMiddleware</c> answers <c>400</c> (<c>ErrorCode</c> <c>InvalidName</c>) to a route whose organization,
/// project or view is no name, before any credential is read (424-241). An operation that documents a <c>400</c> of its
/// own keeps it; the anonymous token endpoint of federated machines answers OAuth errors and is skipped (the operations
/// of <c>RouteNames.Exempt</c>).
/// </para>
/// </summary>
public class InvalidNameResponseDocumentFilter : IDocumentFilter
{
    private const string BadRequestStatusCode = "400";
    private const string ErrorResponseSchemaId = "ErrorResponse";
    private const string OrganizationSegment = "{" + RouteNames.Organization + "}";

    private static readonly FrozenSet<string> Exempt = FrozenSet.ToFrozenSet(
        [Definitions.RouteIds.Access.ExchangeMachineToken],
        StringComparer.Ordinal);

    // The operation ids of the functions of RouteNames.Exempt (a test keeps them in step).
    internal static IReadOnlySet<string> ExemptOperations => Exempt;

    public void Apply(IHttpRequestDataObject req, OpenApiDocument document)
    {
        foreach (var (path, item) in document.Paths)
        {
            if (!path.Contains(OrganizationSegment, StringComparison.Ordinal))
            {
                continue;
            }

            foreach (var operation in item.Operations.Values)
            {
                if (operation.OperationId is { } id && Exempt.Contains(id))
                {
                    continue;
                }

                if (operation.Responses.ContainsKey(BadRequestStatusCode))
                {
                    continue;
                }

                operation.Responses[BadRequestStatusCode] = new OpenApiResponse
                {
                    Description = Definitions.Descriptions.ResponseInvalidName,
                    Content =
                    {
                        [Definitions.ContentTypes.Json] = new OpenApiMediaType
                        {
                            Schema = new OpenApiSchema
                            {
                                Reference = new OpenApiReference { Type = ReferenceType.Schema, Id = ErrorResponseSchemaId },
                            },
                        },
                    },
                };
            }
        }
    }
}
