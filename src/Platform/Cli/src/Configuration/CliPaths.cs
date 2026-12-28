using System;
using System.Collections.Generic;
using System.IO.Abstractions;
using _42.Platform.Cli.Output.Exceptions;
using Microsoft.Identity.Client.Extensions.Msal;

namespace _42.Platform.Cli.Configuration;

// Where sform keeps its files, resolved once per process (Program.Main), so that no other code builds a path from the
// location of the assembly or the user profile:
// - ApplicationDirectory, the folder of the assembly: app.config.json, always;
// - StateDirectory: access.default.json, editor.config.json, auth.discovery.json, project-settings.cache.json and the
//   log files (logs/). Without SFORM_HOME the folder of the assembly for the dotnet tool, as before, and UserDirectory for
//   a standalone build, whose folder may be /opt or a global npm prefix;
// - UserDirectory: the AuthKit session, the Entra ID MSAL cache, telemetry.json and client-configuration.cache.json. Without SFORM_HOME the user's
//   .42for.net folder (%LOCALAPPDATA%\.42for.net on Windows, ~/.42for.net elsewhere), which survives tool updates.
// With SFORM_HOME both are SFORM_HOME. SFORM_HOME must be an absolute path; a relative one, or one that names a file,
// is an input error. A directory that does not exist yet is created by the first write.
public sealed class CliPaths
{
    public const string USER_DIRECTORY_NAME = UserSettingsLocation.DIRECTORY_NAME;
    public const string DEFAULT_LOG_FILE_PATH = "logs/cli.log";

    // A build with SformStandalone=true (Cli.csproj).
    private const bool IsStandalone =
#if STANDALONE
        true;
#else
        false;
#endif

    private readonly IFileSystem _fileSystem;
    private readonly Lazy<string> _userDirectory;
    private readonly bool _isStandalone;

    private CliPaths(IFileSystem fileSystem, string applicationDirectory, string? home, Func<string?> userRootDirectory, bool isStandalone)
    {
        _fileSystem = fileSystem;
        ApplicationDirectory = fileSystem.Path.TrimEndingDirectorySeparator(applicationDirectory);
        Home = home;
        _isStandalone = isStandalone;

        // Read only when needed: with SFORM_HOME the user profile is never touched.
        _userDirectory = new Lazy<string>(() => home ?? fileSystem.Path.Combine(RequireUserRoot(userRootDirectory()), USER_DIRECTORY_NAME));
    }

    public string ApplicationDirectory { get; }

    // The full path of SFORM_HOME, or null when it is not set.
    public string? Home { get; }

    public bool IsHomeSet => Home is not null;

    public string StateDirectory => Home ?? (_isStandalone ? UserDirectory : ApplicationDirectory);

    public string UserDirectory => _userDirectory.Value;

    public string AccessDefaultFile => _fileSystem.Path.Combine(StateDirectory, Constants.ACCESS_DEFAULT_JSON);

    public string EditorConfigFile => _fileSystem.Path.Combine(StateDirectory, Constants.EDITOR_CONFIG_JSON);

    public string AuthDiscoveryFile => _fileSystem.Path.Combine(StateDirectory, Constants.AUTH_DISCOVERY_JSON);

    public string ProjectSettingsCacheFile => _fileSystem.Path.Combine(StateDirectory, Constants.PROJECT_SETTINGS_CACHE_JSON);

    // In the user directory, which survives tool updates and can be written also when the tool's folder cannot.
    public string ClientConfigurationCacheFile => _fileSystem.Path.Combine(UserDirectory, Constants.CLIENT_CONFIGURATION_CACHE_JSON);

    // sform.settings.json, the user's settings (the editor and the default project; IUserSettingsStore).
    public string UserSettingsFile => _fileSystem.Path.Combine(UserDirectory, Constants.USER_SETTINGS_JSON);

    // The files of earlier versions by the section each one held, read until the settings file has that section.
    public IReadOnlyDictionary<string, string> LegacySettingsFiles => new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        [ConfigurationSections.ACCESS] = AccessDefaultFile,
        [ConfigurationSections.EDITOR] = EditorConfigFile,
    };

    // Throws a WrongInputException with the reason when SFORM_HOME is set to something sform cannot use, or when there is
    // no folder for the files of sform.
    public static CliPaths FromEnvironment(IFileSystem fileSystem, Func<string, string?> getVariable)
    {
        return Create(fileSystem, getVariable(SformVariables.HOME), AppContext.BaseDirectory, () => MsalCacheHelper.UserRootDirectory, IsStandalone);
    }

    // The log file template of logging.logFilePath (logs/cli.log by default), under the state directory unless absolute.
    public string GetLogFilePath(string? configuredPath)
    {
        var path = string.IsNullOrWhiteSpace(configuredPath) ? DEFAULT_LOG_FILE_PATH : configuredPath;
        return _fileSystem.Path.GetFullPath(_fileSystem.Path.Combine(StateDirectory, path));
    }

    // The file the daily rolling sink writes on the given day: logs/cli20261108.log.
    public string GetDailyLogFilePath(string? configuredPath, DateTime day)
    {
        var template = GetLogFilePath(configuredPath);
        var directory = _fileSystem.Path.GetDirectoryName(template) ?? StateDirectory;
        var name = $"{_fileSystem.Path.GetFileNameWithoutExtension(template)}{day:yyyyMMdd}{_fileSystem.Path.GetExtension(template)}";
        return _fileSystem.Path.Combine(directory, name);
    }

    // Before a write: SFORM_HOME, or a folder below it, may not exist yet.
    public void EnsureDirectoryOf(string filePath)
    {
        var directory = _fileSystem.Path.GetDirectoryName(filePath);

        if (!string.IsNullOrEmpty(directory))
        {
            _fileSystem.Directory.CreateDirectory(directory);
        }
    }

    internal static CliPaths Create(IFileSystem fileSystem, string? home, string applicationDirectory, Func<string?> userRootDirectory, bool isStandalone = false)
    {
        var paths = new CliPaths(fileSystem, applicationDirectory, ResolveHome(fileSystem, home), userRootDirectory, isStandalone);

        // The log of a standalone build goes there, so it is needed by every command.
        if (isStandalone)
        {
            _ = paths.UserDirectory;
        }

        return paths;
    }

    // Null for a user without a home, as a container may run its process with an id of no user.
    private static string RequireUserRoot(string? directory)
    {
        return string.IsNullOrEmpty(directory)
            ? throw new WrongInputException($"sform found no home folder of the user for its files; set {SformVariables.HOME} to the absolute path of a folder for them.")
            : directory;
    }

    private static string? ResolveHome(IFileSystem fileSystem, string? home)
    {
        if (string.IsNullOrWhiteSpace(home))
        {
            return null;
        }

        var value = home.Trim();

        if (!fileSystem.Path.IsPathFullyQualified(value))
        {
            throw new WrongInputException($"{SformVariables.HOME} must be an absolute path, and '{value}' is relative.");
        }

        var fullPath = fileSystem.Path.TrimEndingDirectorySeparator(fileSystem.Path.GetFullPath(value));

        if (fileSystem.File.Exists(fullPath))
        {
            throw new WrongInputException($"{SformVariables.HOME} must be a directory, and '{fullPath}' is a file.");
        }

        return fullPath;
    }
}
