using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using _42.Monorepo.Cli.Commands;
using _42.Monorepo.Cli.Configuration;
using _42.Monorepo.Cli.Extensions;
using McMaster.Extensions.CommandLineUtils;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Sentry;
using Console = Colorful.Console;

namespace _42.Monorepo.Cli
{
    public class Program
    {
        private const ResponseFileHandling RESPONSE_FILE_HANDLING = ResponseFileHandling.ParseArgsAsLineSeparated;

        private static IHost? _host;
        private static ILogger<Program>? _logger;
        private static LoggingOptions? _loggingOptions;

        public static IHost Host => _host ?? throw new InvalidOperationException("The host app is not initialized.");

        public static async Task<int> Main(string[] args)
        {
            if (InitializeHost(ExpandResponseFile(args)) is { } errorCode)
            {
                return errorCode;
            }

            try
            {
                return await Host.RunCommandLineApplicationAsync();
            }
            catch (UnrecognizedCommandParsingException parsingException)
            {
                parsingException.WriteOutput();

                await Task.Run(() => LogWithSentry(() => _logger.LogWarning(
                    "Unrecognized input at {command}; Arguments: {args}; NearestMatches: {nearestMatches}",
                    parsingException.Command.Name,
                    args,
                    parsingException.NearestMatches.ToList())));
                return ExitCodes.ERROR_INPUT_PARSING;
            }
            catch (CommandParsingException parsingException)
            {
                // Such as an option with a value that it does not allow.
                await System.Console.Error.WriteLineAsync(parsingException.Message);
                return ExitCodes.ERROR_INPUT_PARSING;
            }
            catch (OutsideMonorepoException)
            {
                Console.Write("! ", Color.Magenta);
                Console.WriteLine("The CLI tooling can be used only inside a mono-repository.");
                Console.WriteLine("  A git repository with mrepo.json config file in the root.", Color.DarkGray);
                Console.WriteLine();
                Console.WriteLine("  Command to create new monorepo in any directory:");
                Console.WriteLine("    mrepo new", Color.Magenta);

                await Task.Run(() => LogWithSentry(() => _logger.LogWarning("Called from outside of a monorepo: {args}", new object[] { args })));
                return ExitCodes.ERROR_WRONG_PLACE;
            }
            catch (Exception exception)
            {
                // TODO: [P2] Hot fix for bug https://github.com/natemcmaster/CommandLineUtils/issues/541
                if (exception.GetType() == typeof(InvalidOperationException)
                    && string.Equals(
                        exception.Message,
                        "Enumeration already finished.",
                        StringComparison.OrdinalIgnoreCase))
                {
                    Console.Write("! ", Color.Magenta);
                    Console.WriteLine($"Unknown input: {string.Join(' ', args)}");
                    Console.WriteLine($"  What happened, {ParsingErrorResponseMessages.GetRandom()}?", Color.DarkGray);
                    return ExitCodes.ERROR_INPUT_PARSING;
                }

                Console.WriteWithGradient("# Total mayhem", Color.Yellow, Color.Magenta);
                Console.WriteLine(", the tool is broken! ):", Color.Magenta);

                if (_loggingOptions is not null)
                {
                    Console.WriteLine("  For more info check the log file at:", Color.DarkGray);
                    Console.WriteLine($"    {_loggingOptions.GetTodayLogFullPath()}", Color.DarkGray);
                }

                // The log file stays on the machine, which is gone after a CI job.
                await System.Console.Error.WriteLineAsync($"{exception.GetType().Name}: {exception.Message}");

                await Task.Run(() => LogWithSentry(() => _logger.LogError(exception, "Unhandled exception occurred at input: {args}", new object[] { args })));
                return ExitCodes.ERROR_CRASH;
            }
        }

        // Startup has to know the command before the parser runs, and 'mrepo @file' has it in the file. The parser of this small
        // application reads the file once, as the real one would, because it can be a pipe.
        private static string[] ExpandResponseFile(string[] args)
        {
            if (args is not [['@', ..] file, .. var others])
            {
                return args;
            }

            using var application = new CommandLineApplication();
            application.ResponseFileHandling = RESPONSE_FILE_HANDLING;
            application.UnrecognizedArgumentHandling = UnrecognizedArgumentHandling.StopParsingAndCollect;

            try
            {
                application.Parse(file);
                return [.. application.RemainingArguments, .. others];
            }
            catch (Exception exception) when (exception is CommandParsingException or IOException or UnauthorizedAccessException)
            {
                // The real parser says it.
                return args;
            }
        }

        /// <returns>The exit code when it failed; otherwise null.</returns>
        private static int? InitializeHost(string[] args)
        {
            try
            {
                _host = CreateHostBuilder(args).Build();
                _logger = _host.Services.GetRequiredService<ILogger<Program>>();
                _loggingOptions = Host.Services.GetService<IOptions<LoggingOptions>>()?.Value;
                return null;
            }
            catch (Exception exception) when (GetCauses(exception).Any(cause => cause is InvalidDataException))
            {
                // A mistake in mrepo.json. The outer message names the file, an inner one the place in it.
                foreach (var message in GetCauses(exception).Where(cause => cause is not TargetInvocationException).Select(cause => cause.Message).Distinct())
                {
                    System.Console.Error.WriteLine(message);
                }

                return ExitCodes.ERROR_WRONG_INPUT;
            }
            catch (Exception exception)
            {
                Console.Write("! ", Color.Magenta);
                Console.WriteLine("Totally embarrassing the application failed to initialize, please shout at developers.");
                Console.WriteLine();
                Console.WriteLine(exception.Message);
                Console.WriteLine(exception.StackTrace);
                return ExitCodes.ERROR_CRASH;
            }
        }

        private static IEnumerable<Exception> GetCauses(Exception exception)
        {
            for (var cause = exception; cause is not null; cause = cause.InnerException)
            {
                yield return cause;
            }
        }

        private static IHostBuilder CreateHostBuilder(string[] args)
        {
            return new HostBuilder()
#if DEBUG
                .UseEnvironment(Environments.Development)
#else
                .UseEnvironment(Environments.Production)
#endif
                .UseCommandLineApplication<MonorepoCommand>(args, ConfigureConsoleApplication)
                .UseStartup<Startup>();
        }

        private static void ConfigureConsoleApplication(CommandLineApplication<MonorepoCommand> application)
        {
            application.ResponseFileHandling = RESPONSE_FILE_HANDLING;
            application.AllowArgumentSeparator = true;
            application.MakeSuggestionsInErrorMessage = true;
            application.ShortVersionGetter = null;
            application.SetLongVersionGetter();
        }

        private static void LogWithSentry(Action logOperation)
        {
            if (_loggingOptions is null
                || string.IsNullOrWhiteSpace(_loggingOptions.SentryDsn))
            {
                logOperation();
                return;
            }

            using (SentrySdk.Init(_loggingOptions.SentryDsn))
            {
                logOperation();
            }
        }
    }
}
