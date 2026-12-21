namespace _42.Platform.Cli;

public static class Constants
{
    public const string APPLICATION_CONFIG_JSON = "app.config.json";
    public const string USER_SETTINGS_JSON = "sform.settings.json";

    // The files of the default project and the editor before sform.settings.json, next to the assembly; only read.
    public const string ACCESS_DEFAULT_JSON = "access.default.json";
    public const string EDITOR_CONFIG_JSON = "editor.config.json";
    public const string AUTH_DISCOVERY_JSON = "auth.discovery.json";

    // The project settings that the console output last read, per API and project (ProjectSettingsProvider).
    public const string PROJECT_SETTINGS_CACHE_JSON = "project-settings.cache.json";

    // What each API said about sform's own settings last (ClientConfigurationProvider).
    public const string CLIENT_CONFIGURATION_CACHE_JSON = "client-configuration.cache.json";
    public const string TELEMETRY_JSON = "telemetry.json";
    public const string DIRECTORY_SEPARATOR = "/";
}
