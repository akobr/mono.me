using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO.Abstractions;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using _42.CLI.Toolkit.Output;
using _42.Platform.Cli.Commands.Configuration;
using _42.Platform.Cli.Output;
using _42.Platform.Cli.Services.Processes;
using _42.Platform.Storyteller.ConfigurationFormats;
using _42.Platform.Storyteller.Sdk;
using McMaster.Extensions.CommandLineUtils;
using ConfigurationModel = _42.Platform.Storyteller.Sdk.Configuration;

namespace _42.Platform.Cli.Commands;

// sform run <key> -- <command>: starts the command with the resolved configuration as environment variables. Nothing is
// written to a file, and no message holds a value: they name variables and paths, on the error output, as the standard
// output belongs to the command. This class only prepares the start; Program starts the command after the host has ended,
// and returns its exit code.
[Command(
    CommandNames.RUN,
    Description = "Run an app with its variables (for contributors with secrets).",
    ExtendedHelpText = HelpDetail,
    AllowArgumentSeparator = true,
    UnrecognizedArgumentHandling = UnrecognizedArgumentHandling.StopParsingAndCollect,
    ResponseFileHandling = ResponseFileHandling.Disabled)]
public class RunCommand : BaseContextCommand
{
    // What CommandPath makes of it, for Program.
    internal const string PATH = CommandNames.SFORM + " " + CommandNames.RUN;

    // After the options of 'sform run --help', as it is: the empty first line separates it from them, and no line is
    // longer than 79 characters.
    internal const string HelpDetail = """

        Reads the resolved configuration of the key, and starts the command with its
        values as environment variables.

        Examples:
          sform run exe.shop.web.production -- npm run dev
          sform run exe.shop.web.production --prefix APP_ -- python main.py
          sform run exe.shop.web.production -- sh -c 'echo "$LOG__LEVEL"'

        The variables have the names of the env format: db.host becomes DB__HOST. The
        values live in the environment of the command only; sform writes them to no
        file and to no output. A variable that is set already keeps its value, unless
        --override is given.

        sform ends with the exit code of the command. When it starts nothing, it says
        why on the error output: it never starts a command without its secrets.

        A user needs the ContributorWithSecrets role on the project. A machine needs
        no role but the scopes Configuration.Read and Secrets.Read, in a project that
        gives secrets to machines of its kind.
        """;

    private const string Example = "for example: sform run exe.shop.web.production -- npm run dev";

    private readonly CommandLineApplication _application;
    private readonly IConfigurationsApiClient _configurationApi;
    private readonly ICommandLauncher _launcher;
    private readonly IFileSystem _fileSystem;

    public RunCommand(
        IExtendedConsole console,
        ICommandContext context,
        CommandLineApplication application,
        IConfigurationsApiClient configurationApi,
        ICommandLauncher launcher,
        IFileSystem fileSystem)
        : base(console, context)
    {
        _application = application;
        _configurationApi = configurationApi;
        _launcher = launcher;
        _fileSystem = fileSystem;
    }

    [Argument(0, Description = "An annotation key to start the command with the resolved configuration of.")]
    public string AnnotationKey { get; set; } = string.Empty;

    [Option("--prefix", CommandOptionType.SingleValue, Description = "Prepend this prefix to every variable name, for example APP_ (an ASCII letter, then ASCII letters, digits and '_').")]
    public string? Prefix { get; set; }

    [Option("--override", CommandOptionType.NoValue, Description = "Let the configuration replace a variable that is set already.")]
    public bool IsOverrideRequested { get; set; }

    // The command and its arguments: everything after --, or from the first token that is no option of sform run, as
    // PowerShell drops the first -- in front of a script (npm installs sform.ps1).
    public string[] RemainingArguments { get; set; } = [];

    protected override async Task<int> ExecuteAsync()
    {
        using var encoding = Console.UseUtf8Output();

        if (Prepare() is not { } command)
        {
            return ExitCodes.ERROR_WRONG_INPUT;
        }

        try
        {
            return await ReadVariablesAsync(command);
        }
        catch (ApiException exception) when (exception.StatusCode is not ((int)HttpStatusCode.Unauthorized or (int)HttpStatusCode.Forbidden))
        {
            return ConfigurationReads.WriteReadFailure(Console, isPlainOutput: true, AnnotationKey, exception);
        }
    }

    // Every check before the first call, so that a wrong command line writes its message and nothing else.
    private ProcessStartInfo? Prepare()
    {
        // An option that sform run does not have, or one of the command without -- in front of it.
        if (RemainingArguments.FirstOrDefault() is { } first && first.StartsWith('-'))
        {
            throw new UnrecognizedCommandParsingException(_application, [], $"Unrecognized option '{first}'; the options of the command follow it, {Example}");
        }

        if (!Platform.Storyteller.AnnotationKey.TryParse(AnnotationKey, out var key))
        {
            return Invalid("Please specify a valid annotation key; 'sform assist key' explains them.");
        }

        AnnotationKey = key;

        if (Prefix is not null && !ConfigurationReads.IsValidPrefix(Prefix))
        {
            return Invalid("--prefix must start with an ASCII letter and hold only ASCII letters, digits and '_', for example APP_.");
        }

        if (RemainingArguments.Length == 0 || string.IsNullOrWhiteSpace(RemainingArguments[0]))
        {
            return Invalid($"Please specify the command to start after --, {Example}");
        }

        return _launcher.TryPrepare(RemainingArguments[0], RemainingArguments[1..], out var command, out var problem)
            ? command
            : Invalid(problem);
    }

    private ProcessStartInfo? Invalid(string message)
    {
        Console.WriteErrorLine(message);
        return null;
    }

    private async Task<int> ReadVariablesAsync(ProcessStartInfo command)
    {
        var (resolved, secretsWithheld) = await ConfigurationReads.ReadAsync(_configurationApi, Context, AnnotationKey, isResolved: true);
        var content = ConfigurationReads.ToToken(resolved.Content);
        IReadOnlyList<EnvironmentVariable> variables;

        try
        {
            variables = ConfigurationFormatter.ToEnvironmentVariables(content, Prefix);
        }
        catch (InvalidDocumentException exception)
        {
            ConfigurationReads.WriteInvalidDocument(Console, "as environment variables", exception);
            return ExitCodes.ERROR_WRONG_INPUT;
        }

        var refusals = FindRefusals(variables);

        if (refusals.Count > 0)
        {
            foreach (var refusal in refusals)
            {
                Console.WriteErrorLine(refusal);
            }

            return ExitCodes.ERROR_WRONG_INPUT;
        }

        var exitCode = await CheckBindingsAsync(resolved, secretsWithheld);

        if (exitCode != ExitCodes.SUCCESS)
        {
            return exitCode;
        }

        SetVariables(command.Environment, variables);
        _launcher.Launch(command);
        return ExitCodes.SUCCESS;
    }

    private List<string> FindRefusals(IReadOnlyList<EnvironmentVariable> variables)
    {
        var refusals = new List<string>();
        var reserved = variables.Where(variable => VariableRules.IsReserved(variable.Name) || VariableRules.IsShellStartupFile(variable)).ToList();

        if (reserved.Count > 0)
        {
            refusals.Add($"These names would change how programs start or what they load, and are never set: {VariableRules.Describe(reserved)}. --prefix gives the variables other names.");
        }

        var startupFiles = variables.Where(variable => VariableRules.IsShellStartupFileHere(variable, _fileSystem)).ToList();

        if (startupFiles.Count > 0)
        {
            refusals.Add($"An interactive sh would run a file of the current folder, as its name is the value of this variable: {VariableRules.Describe(startupFiles)}. Start the command in another folder, or give the variables other names with --prefix.");
        }

        refusals.AddRange(VariableRules.FindInvalidValues(variables));
        return refusals;
    }

    // A caller without the right to secrets gets the expressions of the bindings, and no header says so; the same goes for
    // a pair that does not exist. Only the effective document tells such an expression from a value with an @. Without an
    // @ in any value one read is enough. The header that the API withheld the secrets is about the caller, whatever the
    // configuration holds, so the effective document also tells whether it has any.
    private async Task<int> CheckBindingsAsync(ConfigurationModel resolved, string? secretsWithheld)
    {
        var values = ConfigurationMasks.ReadValues(ConfigurationReads.ToToken(resolved.Content));

        if (secretsWithheld is null && !values.Any(value => value.Kind == DocumentValueKind.String && value.Value.Contains('@', StringComparison.Ordinal)))
        {
            return ExitCodes.SUCCESS;
        }

        var effective = await ConfigurationReads.ReadEffectiveAsync(_configurationApi, Context, AnnotationKey);

        if (effective.Version != resolved.Version || !string.Equals(effective.Hash, resolved.Hash, StringComparison.Ordinal))
        {
            Console.WriteErrorLine("The configuration changed while sform read it; run the command again.");
            return ExitCodes.ERROR_SERVICE_FAILURE;
        }

        var effectiveValues = ConfigurationMasks.ByPath(ConfigurationMasks.ReadValues(ConfigurationReads.ToToken(effective.Content)));
        var unresolved = ConfigurationMasks.FindUnresolved(values, effectiveValues);

        if (secretsWithheld is not null && (unresolved.Count > 0 || ConfigurationMasks.HasObjectBindingThatMayNeedSecrets(values, effectiveValues)))
        {
            var hint = ConfigurationReads.WithheldHint(secretsWithheld);
            Console.WriteErrorLine($"The API withheld the secrets of the configuration ({secretsWithheld}): the values of secret bindings are their expressions.{(hint is null ? string.Empty : " " + hint)}");
            return ExitCodes.ERROR_WRONG_INPUT;
        }

        if (unresolved.Count == 0)
        {
            return ExitCodes.SUCCESS;
        }

        Console.WriteErrorLine($"These values are binding expressions that were not resolved: {ConfigurationReads.Paths(unresolved)}. The key/value pair does not exist, or it is a secret that you may not read: a user needs the ContributorWithSecrets role on the project, and a machine the scope Secrets.Read. Or @config copied the expression of another value: it reads the values before they are resolved, so repeat the binding there instead.");
        return ExitCodes.ERROR_WRONG_INPUT;
    }

    // The environment compares its names as the system does: without case on Windows, exactly elsewhere.
    private void SetVariables(IDictionary<string, string?> environment, IReadOnlyList<EnvironmentVariable> variables)
    {
        var kept = new List<EnvironmentVariable>();

        foreach (var variable in variables)
        {
            if (!IsOverrideRequested && environment.TryGetValue(variable.Name, out var existing))
            {
                if (!string.Equals(existing, variable.Value, StringComparison.Ordinal))
                {
                    kept.Add(variable);
                }

                continue;
            }

            environment[variable.Name] = variable.Value;
        }

        if (variables.Count == 0)
        {
            Console.WriteErrorLine($"The configuration for '{AnnotationKey}' has no values; the command starts without variables of it.");
        }

        if (kept.Count > 0)
        {
            Console.WriteErrorLine($"Set already, and kept instead of the configuration (--override replaces them): {VariableRules.Describe(kept)}.");
        }
    }
}
