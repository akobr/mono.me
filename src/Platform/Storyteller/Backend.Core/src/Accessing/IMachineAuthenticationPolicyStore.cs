namespace _42.Platform.Storyteller.Accessing;

public interface IMachineAuthenticationPolicyStore
{
    Task<MachineAuthenticationPolicy?> GetAsync(string organization, string project);

    // The stored policy past a cache of the store: for a change that depends on it and for the settings that show it.
    Task<MachineAuthenticationPolicy?> GetCurrentAsync(string organization, string project)
    {
        return GetAsync(organization, project);
    }

    // A changed policy writes the caller's access audit record with it.
    Task SetAsync(string organization, string project, MachineAuthenticationPolicy policy, AccessCaller caller);
}
