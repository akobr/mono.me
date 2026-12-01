using System.Net;
using System.Reflection;

using _42.Platform.Exhibition.Shared.UnitTests.Support;

using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

namespace _42.Platform.Exhibition.Shared.UnitTests;

// GET /: who answers. The SPA wakes a sleeping service with it.
public sealed class RootEndpointTests
{
    // The test hosts the service in its own process, so the service's assembly is this one.
    private static readonly string Version = InformationalVersion(typeof(RootEndpointTests).Assembly);

    [Fact]
    public async Task Root_NamesTheAppItsSolutionAndTheVersion()
    {
        await using var host = await ExhibitionTestHost.StartAsync();

        using var response = await host.Client.SendAsync(Requests.Get("/", origin: ExhibitionTestHost.Origin));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Header("Access-Control-Allow-Origin").ShouldBe(ExhibitionTestHost.Origin);
        (await response.Content.ReadAsStringAsync()).ShouldBe($$"""{"app":"test","solution":"rst.test","version":"{{Version}}"}""");
    }

    // The Director has no Solution: the member is absent, not null.
    [Fact]
    public async Task Root_WithoutASolution_HasNoSuchMember()
    {
        await using var host = await ExhibitionTestHost.StartAsync(configure: options => options.ServiceName = "director", solution: null);

        using var response = await host.Client.SendAsync(Requests.Get("/"));

        (await response.Content.ReadAsStringAsync()).ShouldBe($$"""{"app":"director","version":"{{Version}}"}""");
    }

    [Fact]
    public void ServiceInfo_TakesTheVersionOfTheServicesAssembly()
    {
        var shared = typeof(ServiceInfo).Assembly;

        var info = ServiceInfo.Of("crm", "rst.crm", Environment(shared.GetName().Name!));

        info.ShouldBe(new ServiceInfo("crm", "rst.crm", InformationalVersion(shared)));
        info.Version.ShouldNotBeNullOrWhiteSpace();
    }

    [Theory]
    [InlineData("")]
    [InlineData("42.Platform.Exhibition.NoSuchAssembly")]
    public void ServiceInfo_OfAHostWithANameOfItsOwn_TakesTheEntryAssembly(string applicationName)
    {
        var info = ServiceInfo.Of("crm", null, Environment(applicationName));

        info.Version.ShouldBe(InformationalVersion(Assembly.GetEntryAssembly()!));
    }

    private static string InformationalVersion(Assembly assembly)
    {
        return assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;
    }

    private static IHostEnvironment Environment(string applicationName)
    {
        return new TestEnvironment(applicationName);
    }

    private sealed class TestEnvironment(string applicationName) : IHostEnvironment
    {
        public string ApplicationName { get; set; } = applicationName;

        public string EnvironmentName { get; set; } = Environments.Production;

        public string ContentRootPath { get; set; } = string.Empty;

        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
