using System.Reflection;
using _42.CLI.Toolkit.Output;
using _42.Monorepo.Cli.Commands;
using _42.Monorepo.Cli.Triggers;
using McMaster.Extensions.CommandLineUtils;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Moq;
using Shouldly;
using Xunit;

namespace _42.Monorepo.Cli.UnitTests.Testing;

/// <summary>
/// Runs a command line of the tool in this process, with its real services and a scripted console.
/// </summary>
internal static class MrepoTool
{
    public static Task<int> RunAsync(GitSandbox git, string folder, ScriptedConsole console, params string[] arguments)
    {
        return RunAsync(git, folder, console, _ => { }, arguments);
    }

    /// <param name="git">The repository.</param>
    /// <param name="folder">The current folder in the repository.</param>
    /// <param name="console">The console with the answers.</param>
    /// <param name="replaceServices">Adds services that replace the ones of the tool.</param>
    /// <param name="arguments">The command line.</param>
    public static async Task<int> RunAsync(GitSandbox git, string folder, ScriptedConsole console, Action<IServiceCollection> replaceServices, params string[] arguments)
    {
        // The tool keeps the root of the repository for its whole process, and a test has a repository of its own.
        var rootDirectory = typeof(MonorepoDirectoryFunctions)
            .GetField("_monorepoRootDirectory", BindingFlags.NonPublic | BindingFlags.Static)
            .ShouldNotBeNull();
        var originalRootDirectory = rootDirectory.GetValue(null);
        rootDirectory.SetValue(null, git.Path);

        try
        {
            return await RunInRepositoryAsync(git, folder, console, replaceServices, arguments);
        }
        finally
        {
            rootDirectory.SetValue(null, originalRootDirectory);
        }
    }

    private static async Task<int> RunInRepositoryAsync(GitSandbox git, string folder, ScriptedConsole console, Action<IServiceCollection> replaceServices, string[] arguments)
    {
        var configuration = new ConfigurationBuilder()
            .AddJsonFile(Path.Combine(git.Path, Constants.MONOREPO_CONFIG_JSON))
            .Build();

        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddSingleton<IExtendedConsole>(console);
        new Startup(Mock.Of<IHostEnvironment>(environment => environment.EnvironmentName == Environments.Production))
            .ConfigureServices(services, configuration);
        services.AddLogging(logging => logging.ClearProviders());

        // The tests can run in a job of GitHub Actions, which would change the messages.
        services.AddSingleton(Mock.Of<IProcessEnvironment>());
        services.AddSingleton(Mock.Of<IHostApplicationLifetime>());
        replaceServices(services);

        await using var provider = services.BuildServiceProvider();
        provider.GetRequiredService<ICommandContext>().ReInitialize(folder);

        using var application = new CommandLineApplication<MonorepoCommand>();
        application.Conventions
            .UseDefaultConventions()
            .UseConstructorInjection(provider);

        var exitCode = await application.ExecuteAsync(arguments, TestContext.Current.CancellationToken);
        console.UnansweredQuestions.ShouldBeEmpty();
        return exitCode;
    }
}
