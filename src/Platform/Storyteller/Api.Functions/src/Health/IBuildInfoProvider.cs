using _42.Platform.Storyteller.Api.V1.Models;

namespace _42.Platform.Storyteller.Api.Health;

public interface IBuildInfoProvider
{
    // The build of the running API, or null when no commit is known.
    BuildInfo? Get();
}
