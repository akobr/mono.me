using System.Net;

using _42.Platform.Storyteller.Api.Health;
using _42.Platform.Storyteller.Api.Models;
using _42.Platform.Storyteller.Api.Security;
using _42.Platform.Storyteller.Api.V1.Models;

using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.Azure.WebJobs.Extensions.OpenApi.Core.Attributes;

namespace _42.Platform.Storyteller.Api.V1;

public class HealthHttp
{
    private readonly IBuildInfoProvider _builds;

    public HealthHttp(IBuildInfoProvider builds)
    {
        _builds = builds;
    }

    // Anonymous and without a guard: it reads nothing of a tenant. Never cached, as a cached answer would hide a deployment.
    [Function(nameof(GetBuild))]
    [MachineAllowed]
    [OpenApiOperation(Definitions.RouteIds.Health.GetBuild, Definitions.Tags.Health, Description = "Anonymous. The build of the running API: its commit, when its package was built, and its Sentry release while errors are reported to Sentry. Never cached (Cache-Control: no-store).")]
    [OpenApiResponseWithBody(HttpStatusCode.OK, Definitions.ContentTypes.Json, typeof(BuildInfo), Description = "The build: Commit (40 lower-case hex characters), BuiltAt (from the package's build.json, absent without it) and Release (absent while errors are not reported to Sentry).")]
    [OpenApiResponseWithoutBody(HttpStatusCode.NotFound, Description = "The build is not known.")]
    [OpenApiResponseWithBody(HttpStatusCode.InternalServerError, Definitions.ContentTypes.Json, typeof(ErrorResponse), Description = Definitions.Descriptions.ResponseInternalServerError)]
    public IActionResult GetBuild(
        [HttpTrigger(AuthorizationLevel.Anonymous, Definitions.Methods.Get, Route = Definitions.Routes.Health.V1.Build)]
        HttpRequestData request)
    {
        request.MarkNoStore();
        var build = _builds.Get();
        return build is null ? new NotFoundResult() : new OkObjectResult(build);
    }
}
