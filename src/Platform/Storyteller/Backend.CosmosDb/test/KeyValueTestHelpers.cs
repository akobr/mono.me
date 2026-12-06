#nullable enable

using System;
using System.Threading.Tasks;
using _42.Platform.Storyteller.Entities.Access;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.DependencyInjection;

namespace _42.Platform.Storyteller.Backend.CosmosDb.UnitTests;

internal static class KeyValueTestHelpers
{
    // The policy lives on the project's access point; tests of the policy create one first.
    public static async Task<string> CreateProjectWithAccessPointAsync(this ITestContext context, string name)
    {
        var project = $"kv-{name}-{Guid.NewGuid().ToString("N")[..12]}";
        var core = context.Services.GetRequiredService<IContainerRepositoryProvider>().GetCore().Container;
        await core.CreateItemAsync(
            new AccessPointEntity { Key = $"{TestConstants.Organization}.{project}", AccessMap = new() },
            new PartitionKey("access"));
        return project;
    }

    // The access point of a project whose buffered usage counts or binding reads a test flushes: the flush drops those of
    // a project without one, as of a purged project (424-390).
    public static async Task CreateAccessPointAsync(this ITestContext context, string organization, string project)
    {
        var core = context.Services.GetRequiredService<IContainerRepositoryProvider>().GetCore().Container;
        await core.CreateItemAsync(
            new AccessPointEntity { Key = $"{organization}.{project}", AccessMap = new() },
            new PartitionKey("access"));
    }
}
