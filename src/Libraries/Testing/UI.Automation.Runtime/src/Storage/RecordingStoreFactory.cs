using System.IO.Abstractions;
using _42.Testing.UI.Automation.Runtime.Reporting;
using _42.Testing.UI.Automation.Runtime.Settings;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace _42.Testing.UI.Automation.Runtime.Storage;

// The recording store of Recording:Store: none without that section; for Folder (built in) the folder
// of Recording:Store:Folder:Path, relative to the settings' directory like Execution:ArtifactsPath; for another kind the
// store of the registered provider of that kind (IUiAutomationSetup.RecordingStoreProviders), from its section
// Recording:Store:<Kind>. Under Recording:Store:Prefix when it is set. Settings that make no store (no kind, an unknown
// kind, a missing path or URL) and a provider that refuses its section throw UiAutomationSettingsException.
public static class RecordingStoreFactory
{
    // fileSystem: the folder store's; the services' IFileSystem, else System.IO, when null.
    public static IRecordingStore? Create(
        UiAutomationSettings settings,
        IReadOnlyList<IRecordingStoreProvider> providers,
        IServiceProvider services,
        ILogger logger,
        IFileSystem? fileSystem = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(providers);
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(logger);

        var store = settings.Recording.Store;
        if (!store.IsConfigured && !settings.Configuration.GetSection(SettingsValidator.RecordingStoreSection).Exists())
        {
            return null;
        }

        var errors = SettingsValidator.ValidateRecordingStore(store, providers.Select(provider => provider.Kind));
        if (errors.Count > 0)
        {
            throw new UiAutomationSettingsException(errors, settings.Sources);
        }

        var kind = store.Kind!.Trim();
        IRecordingStore created;
        if (string.Equals(kind, RecordingStoreSettings.FolderKind, StringComparison.OrdinalIgnoreCase))
        {
            fileSystem ??= services.GetService(typeof(IFileSystem)) as IFileSystem ?? new FileSystem();
            created = new FolderRecordingStore(settings.ResolvePath(store.Folder.Path!.Trim()), fileSystem);
        }
        else
        {
            var provider = providers.First(candidate => string.Equals(candidate.Kind, kind, StringComparison.OrdinalIgnoreCase));
            try
            {
                created = provider.Create(ReporterServices.For(services, settings.Configuration, logger), settings.Configuration.GetSection($"{SettingsValidator.RecordingStoreSection}:{provider.Kind}"));
            }
            catch (Exception exception) when (exception is not UiAutomationSettingsException)
            {
                throw new UiAutomationSettingsException($"{SettingsValidator.RecordingStoreSection}:{provider.Kind}: {exception.Message}", exception);
            }
        }

        var prefix = store.NormalizedPrefix;
        return prefix.Length == 0 ? created : new PrefixedRecordingStore(created, prefix);
    }
}
