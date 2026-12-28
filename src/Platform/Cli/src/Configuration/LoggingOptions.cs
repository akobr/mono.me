namespace _42.Platform.Cli.Configuration;

public class LoggingOptions
{
    // Relative to the state directory (CliPaths.GetLogFilePath): next to the assembly, in the user's .42for.net folder (a standalone build), or in SFORM_HOME.
    public string LogFilePath { get; set; } = CliPaths.DEFAULT_LOG_FILE_PATH;

    // logging.sentryDsn; without it the platform's value, then the built-in one (ClientConfigurationOptionsSetup). Empty
    // turns the error reports off.
    public string? SentryDsn { get; set; }
}
