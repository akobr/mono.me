using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using System.Reflection;
using System.Text.Json;

using _42.Platform.Storyteller.Api.ErrorReporting;
using _42.Platform.Storyteller.Api.Health;
using _42.Platform.Storyteller.Api.V1;
using _42.Platform.Storyteller.Api.V1.Models;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.WebJobs.Extensions.OpenApi.Core.Attributes;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using static _42.Platform.Storyteller.Api.Functions.UnitTests.Health.BuildInfoProviderTests;

namespace _42.Platform.Storyteller.Api.Functions.UnitTests.Health;

// GET v1/health/build: anonymous, never cached, 200 with the build or 404 without one; the Sentry release only while
// errors go to Sentry.
public class HealthHttpTests
{
    // The item key of the ASP.NET Core integration, where FunctionContext.GetHttpContext() looks.
    private const string HttpContextItem = "HttpRequestContext";

    [Fact]
    public void GetBuild_AKnownBuild_Answers200WithIt()
    {
        var build = new BuildInfo { Commit = Commit, BuiltAt = BuiltAt };
        var request = Request();

        var result = new HealthHttp(new FixedBuild(build)).GetBuild(request);

        result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeSameAs(build);
        CacheControl(request).ShouldBe("no-store");
    }

    [Fact]
    public void GetBuild_AnUnknownBuild_Answers404WithoutABody()
    {
        var request = Request();

        var result = new HealthHttp(new FixedBuild(null)).GetBuild(request);

        result.ShouldBeOfType<NotFoundResult>();
        CacheControl(request).ShouldBe("no-store");
    }

    // PascalCase like every model of the API, and a null property left out (Program.cs: WhenWritingNull).
    [Fact]
    public void GetBuild_TheBody_HasTheCommitAndTheTime_WithoutNulls()
    {
        var provider = Provider(Files(BuildJson(Commit, BuiltAtText)), dsn: null);

        var result = new HealthHttp(provider).GetBuild(Request());

        JsonSerializer.Serialize(result.ShouldBeOfType<OkObjectResult>().Value, FunctionTestDoubles.ApiJsonSerializerOptions)
            .ShouldBe($$"""{"Commit":"{{Commit}}","BuiltAt":"2026-12-06T10:00:00+00:00"}""");
    }

    [Fact]
    public void GetBuild_WithAValidSentryDsn_CarriesTheReleaseOfTheBuild()
    {
        var provider = Provider(new MockFileSystem(), ErrorReportingHarness.Dsn);

        var build = new HealthHttp(provider).GetBuild(Request()).ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<BuildInfo>();

        build.Commit.ShouldBe(Commit);
        build.Release.ShouldBe(ErrorReportingEntryPoint.GetRelease());
        build.Release.ShouldStartWith("42.Platform.Storyteller.Api.Functions@");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not a dsn")]
    [InlineData("https://o1.ingest.de.sentry.io/1")]
    public void GetBuild_WithoutAValidSentryDsn_LeavesTheReleaseOut(string? dsn)
    {
        var provider = Provider(new MockFileSystem(), dsn);

        var result = new HealthHttp(provider).GetBuild(Request());

        result.ShouldBeOfType<OkObjectResult>().Value.ShouldBeOfType<BuildInfo>().Release.ShouldBeNull();
        JsonSerializer.Serialize(((OkObjectResult)result).Value, FunctionTestDoubles.ApiJsonSerializerOptions).ShouldNotContain("Release");
    }

    // No build, no release either: the answer is 404.
    [Fact]
    public void GetBuild_WithoutACommit_Answers404AlsoWithASentryDsn()
    {
        var provider = new BuildInfoProvider(new MockFileSystem(), NullLogger.Instance, Configuration(ErrorReportingHarness.Dsn), AppDirectory, assemblyCommit: string.Empty);

        new HealthHttp(provider).GetBuild(Request()).ShouldBeOfType<NotFoundResult>();
    }

    // Anonymous: the host lets anyone in, and the OpenAPI document asks for no credentials.
    [Fact]
    public void GetBuild_IsAnonymous_WithoutOpenApiSecurity()
    {
        var method = typeof(HealthHttp).GetMethod(nameof(HealthHttp.GetBuild))!;
        var trigger = method.GetParameters()
            .Select(parameter => parameter.GetCustomAttribute<HttpTriggerAttribute>())
            .OfType<HttpTriggerAttribute>()
            .ShouldHaveSingleItem();

        method.GetCustomAttribute<FunctionAttribute>()!.Name.ShouldBe(nameof(HealthHttp.GetBuild));
        trigger.AuthLevel.ShouldBe(AuthorizationLevel.Anonymous);
        trigger.Methods.ShouldNotBeNull().ShouldBe([Definitions.Methods.Get]);
        trigger.Route.ShouldBe("v1/health/build");
        method.GetCustomAttributes<OpenApiSecurityAttribute>().ShouldBeEmpty();
        typeof(HealthHttp).GetCustomAttributes<OpenApiSecurityAttribute>().ShouldBeEmpty();
        method.GetCustomAttribute<OpenApiOperationAttribute>()!.Tags.ShouldBe([Definitions.Tags.Health]);
    }

    // A request without any user or machine (no claims, no machine identity), as the middlewares pass one without
    // credentials: no guard refuses it, and no response header needs the ASP.NET Core integration to be there.
    [Fact]
    public void GetBuild_NeedsNoUserOrMachine()
    {
        var (_, request) = FunctionTestDoubles.CreateRequest(new ServiceCollection().BuildServiceProvider());

        request.FunctionContext.Items.ShouldBeEmpty();

        var result = new HealthHttp(new FixedBuild(new BuildInfo { Commit = Commit })).GetBuild(request);

        result.ShouldBeOfType<OkObjectResult>();
    }

    // One provider for the process; a file system a host already registered is kept.
    [Fact]
    public void AddBuildInfo_RegistersOneProvider_AndKeepsAGivenFileSystem()
    {
        var files = new MockFileSystem();
        using var services = new ServiceCollection()
            .AddLogging()
            .AddSingleton(Configuration(dsn: null))
            .AddSingleton<IFileSystem>(files)
            .AddBuildInfo()
            .BuildServiceProvider();

        var provider = services.GetRequiredService<IBuildInfoProvider>();

        provider.ShouldBeOfType<BuildInfoProvider>();
        services.GetRequiredService<IBuildInfoProvider>().ShouldBeSameAs(provider);
        services.GetRequiredService<IFileSystem>().ShouldBeSameAs(files);

        // As the worker activates a function class.
        ActivatorUtilities.CreateInstance<HealthHttp>(services).GetBuild(Request()).ShouldBeOfType<OkObjectResult>();
    }

    // Without one it registers the real file system, and the build is the commit compiled into the API, the one its
    // informational version (the Sentry release) ends with.
    [Fact]
    public void AddBuildInfo_WithoutAFileSystem_RegistersTheRealOne_AndTheBuildIsTheAssemblysCommit()
    {
        using var services = new ServiceCollection()
            .AddLogging()
            .AddSingleton(Configuration(dsn: null))
            .AddBuildInfo()
            .BuildServiceProvider();

        services.GetRequiredService<IFileSystem>().ShouldBeOfType<FileSystem>();

        var build = services.GetRequiredService<IBuildInfoProvider>().Get();
        var informational = typeof(HealthHttp).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;

        build.ShouldNotBeNull("the API is built from git");
        build.Commit.ShouldMatch("^[0-9a-f]{40}$");
        informational.ShouldContain($"+{build.Commit[..10]}", Case.Sensitive);
        build.Release.ShouldBeNull();
    }

    private static BuildInfoProvider Provider(MockFileSystem files, string? dsn)
    {
        return new BuildInfoProvider(files, NullLogger.Instance, Configuration(dsn), AppDirectory, Commit);
    }

    private static IConfiguration Configuration(string? dsn)
    {
        return new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Sentry:Dsn"] = dsn })
            .Build();
    }

    // An anonymous request with the ASP.NET Core integration, whose response takes the headers.
    private static TestHttpRequestData Request()
    {
        var (_, request) = FunctionTestDoubles.CreateRequest(new ServiceCollection().BuildServiceProvider());
        request.FunctionContext.Items[HttpContextItem] = new DefaultHttpContext();
        return request;
    }

    private static string CacheControl(TestHttpRequestData request)
    {
        return ((HttpContext)request.FunctionContext.Items[HttpContextItem]).Response.Headers.CacheControl.ToString();
    }

    private sealed class FixedBuild(BuildInfo? build) : IBuildInfoProvider
    {
        public BuildInfo? Get() => build;
    }
}
