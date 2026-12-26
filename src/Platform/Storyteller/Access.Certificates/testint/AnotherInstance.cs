using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace _42.Platform.Storyteller.Access.Certificates.IntegrationTests;

// The services of another instance of the API on the same storage: it has nothing cached, and a test can replace a
// service of it (the last registration wins).
internal static class AnotherInstance
{
    public static ServiceProvider Create(CosmosFixture fixture, Action<IServiceCollection>? replace = null)
    {
        var services = new ServiceCollection();
        services.AddLogging(builder => builder.AddConsole().SetMinimumLevel(LogLevel.Error));
        services.AddCosmosDbAnnotations(fixture.Configuration);
        services.AddApiKeyMachineAccess();
        services.AddCertificateMachineAccess(fixture.Configuration);
        replace?.Invoke(services);
        return services.BuildServiceProvider();
    }
}
