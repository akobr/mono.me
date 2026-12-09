using System.IO.Abstractions;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace _42.Platform.Storyteller.Api.Health;

public static class HealthEntryPoint
{
    // The build of the running API (GET v1/health/build): one provider that reads the build once.
    public static IServiceCollection AddBuildInfo(this IServiceCollection services)
    {
        services.TryAddSingleton<IFileSystem, FileSystem>();
        services.TryAddSingleton<IBuildInfoProvider, BuildInfoProvider>();
        return services;
    }
}
