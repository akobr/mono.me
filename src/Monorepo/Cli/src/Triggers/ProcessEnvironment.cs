using System;

namespace _42.Monorepo.Cli.Triggers;

public sealed class ProcessEnvironment : IProcessEnvironment
{
    public string? GetVariable(string name)
    {
        return Environment.GetEnvironmentVariable(name);
    }
}
