using System.IO.Abstractions;
using _42.Monorepo.Cli.Processes;
using _42.Monorepo.Cli.Triggers;
using Microsoft.Extensions.Hosting;
using Moq;

namespace _42.Monorepo.Cli.UnitTests.Testing;

internal static class ProcessRunners
{
    /// <summary>
    /// Creates a runner that starts the real programs.
    /// </summary>
    /// <param name="stopping">Says that the tool was stopped with Ctrl+C.</param>
    public static ProcessRunner Create(CancellationToken stopping = default)
    {
        return new ProcessRunner(
            new FileSystem(),
            new ProcessEnvironment(),
            Mock.Of<IHostApplicationLifetime>(lifetime => lifetime.ApplicationStopping == stopping));
    }
}
