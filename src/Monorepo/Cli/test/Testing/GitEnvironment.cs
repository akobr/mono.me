using System.Runtime.CompilerServices;

namespace _42.Monorepo.Cli.UnitTests.Testing;

/// <summary>
/// Gives all tests the same git: the settings of the machine, such as its hooks, and the variables of the user do not count.
/// </summary>
internal static class GitEnvironment
{
    // The programs that the tests start get these variables too.
    [ModuleInitializer]
    public static void Initialize()
    {
        Environment.SetEnvironmentVariable("GIT_CONFIG_GLOBAL", "/dev/null");
        Environment.SetEnvironmentVariable("GIT_CONFIG_NOSYSTEM", "1");

        foreach (var name in new[] { "AUTHOR_NAME", "AUTHOR_EMAIL", "AUTHOR_DATE", "COMMITTER_NAME", "COMMITTER_EMAIL", "COMMITTER_DATE", "DIR", "WORK_TREE", "INDEX_FILE", "OBJECT_DIRECTORY", "PREFIX" })
        {
            Environment.SetEnvironmentVariable($"GIT_{name}", null);
        }
    }
}
