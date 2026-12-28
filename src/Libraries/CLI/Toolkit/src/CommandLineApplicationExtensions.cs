using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using McMaster.Extensions.CommandLineUtils;

namespace _42.CLI.Toolkit;

public static class CommandLineApplicationExtensions
{
    public static Task<int> ExecuteByNameAsync(this IReadOnlyCollection<CommandLineApplication> commands, string commandName)
    {
        return commands.First(c => c.Name == commandName).ExecuteAsync(Array.Empty<string>());
    }

    // --version prints the version of the started application.
    public static void SetLongVersionGetter(this CommandLineApplication application)
    {
        application.SetLongVersionGetter(Assembly.GetEntryAssembly() ?? Assembly.GetExecutingAssembly());
    }

    // --version prints the version of the assembly.
    public static void SetLongVersionGetter(this CommandLineApplication application, Assembly assembly)
    {
        application.LongVersionGetter = () => GetVersion(assembly);
    }

    private static string GetVersion(Assembly assembly)
    {
        var fileVersionAttribute = assembly.GetCustomAttribute<AssemblyFileVersionAttribute>();
        var informationalVersionAttribute = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>();
        var result = new StringBuilder();

        if (fileVersionAttribute is not null)
        {
            result.Append(fileVersionAttribute.Version);
        }
        else
        {
            result.Append(assembly.GetName().Version?.ToString() ?? "unknown-version");
        }

        if (informationalVersionAttribute is not null)
        {
            result.Append($" ({informationalVersionAttribute.InformationalVersion})");
        }

        return result.ToString();
    }
}
