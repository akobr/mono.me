using System.Reflection;
using System.Text.Json.Serialization;

using Microsoft.Extensions.Hosting;

namespace _42.Platform.Exhibition.Shared;

// The answer of GET /: who answers, without a read of the platform. The SPA wakes a sleeping service with it. The
// Director has no Solution, and then the member is absent.
public sealed record ServiceInfo(
    string App,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Solution,
    string Version)
{
    // The version of the service's own assembly, as its build stamped it. The application name of the host is the
    // entry assembly of a running service, and the service's assembly when a test hosts it.
    public static ServiceInfo Of(string app, string? solution, IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(environment);

        var assembly = Find(environment.ApplicationName) ?? Assembly.GetEntryAssembly();
        var version = assembly?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? assembly?.GetName().Version?.ToString()
            ?? "0.0.0";

        return new ServiceInfo(app, solution, version);
    }

    private static Assembly? Find(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        try
        {
            return Assembly.Load(new AssemblyName(name));
        }
        catch (Exception exception) when (exception is IOException or BadImageFormatException)
        {
            // A host with a name of its own choice: the entry assembly it is.
            return null;
        }
    }
}
