using Microsoft.Extensions.Configuration;

namespace _42.Testing.UI.Automation;

// Creates the recording store of a kind beyond the built-in Folder (e.g. AzureBlob), registered by the consuming project
// (IUiAutomationSetup.RecordingStoreProviders). The runtime calls it when Recording:Store:Kind names the kind; section is
// Recording:Store:<Kind>. Throws with a message that names the missing or wrong setting.
public interface IRecordingStoreProvider
{
    // The kind Recording:Store:Kind names, e.g. AzureBlob.
    string Kind { get; }

    IRecordingStore Create(IServiceProvider services, IConfiguration section);
}
