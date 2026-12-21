using _42.Platform.Storyteller.Clients;

namespace _42.Platform.Cli.PlatformConfiguration;

public interface IClientConfigurationProvider
{
    // What the platform says about sform's own settings; every member it says nothing about is null. Never throws.
    ClientConfiguration Get();
}
