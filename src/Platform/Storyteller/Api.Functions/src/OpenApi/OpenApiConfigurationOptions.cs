using Microsoft.Azure.WebJobs.Extensions.OpenApi.Core.Configurations;
using Microsoft.Azure.WebJobs.Extensions.OpenApi.Core.Enums;
using Microsoft.OpenApi.Models;
using Newtonsoft.Json.Serialization;
using Microsoft.Azure.WebJobs.Extensions.OpenApi.Core.Abstractions;
using _42.Platform.Storyteller.Api.OpenApi.Filters;

namespace _42.Platform.Storyteller.Api.OpenApi;

public class OpenApiConfigurationOptions : DefaultOpenApiConfigurationOptions
{
    public override OpenApiInfo Info { get; set; } = new()
    {
        Version = ThisAssembly.AssemblyFileVersion,
        Title = "2S-API",
        Description = "The 2S-API is a RESTful API for interacting with the 2S Platform.",
        License = new OpenApiLicense
        {
            Name = "MIT License",
            Url = new Uri("https://opensource.org/licenses/MIT"),
        },
        Contact = new OpenApiContact
        {
            Name = "Ales Kobr",
            Email = "kobr.ales@outlook.com",
            Url = new Uri("https://42for.net/"),
        },
    };

    public override OpenApiVersionType OpenApiVersion { get; set; } = OpenApiVersionType.V3;

    public override NamingStrategy NamingStrategy { get; set; } = new DefaultNamingStrategy();

    public override List<IDocumentFilter> DocumentFilters { get; set; } =
    [
        new AnnotationDocumentFilter(),
        new ProjectSettingsDocumentFilter(),
        new AccountRoleSchemaDocumentFilter(),
        new MachineCredentialKindDocumentFilter(),
        new MachineScopeDocumentFilter(),
        new ViewTransferSchemaDocumentFilter(),
        new ApiKeySecuritySchemeDocumentFilter(),
        new MtlsSecuritySchemeDocumentFilter(),
        new OAuthSecuritySchemeDocumentFilter(),
        new MachineSecurityRequirementDocumentFilter(),
        new DiffUnifiedResponseDocumentFilter(),
        new ConfigurationFormatResponseDocumentFilter(),
        new NullableEnumDefaultDocumentFilter(),
        new DateOnlySchemaDocumentFilter(),
        new ByteArraySchemaDocumentFilter(),
        new ForbiddenResponseDocumentFilter(),
        new InvalidNameResponseDocumentFilter(),
        new ErrorResponseDocumentFilter(),
    ];
}
