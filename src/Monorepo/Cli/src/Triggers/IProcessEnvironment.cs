namespace _42.Monorepo.Cli.Triggers;

/// <summary>
/// The environment variables of this process.
/// </summary>
public interface IProcessEnvironment
{
    string? GetVariable(string name);
}
