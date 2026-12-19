namespace _42.Testing.UI.Automation.Storage.AzureBlob.UnitTests.Fakes;

// The services a provider gets: the given instances, each answering the types it is.
internal sealed class FakeServices(params object[] services) : IServiceProvider
{
    public object? GetService(Type serviceType)
    {
        return services.FirstOrDefault(serviceType.IsInstanceOfType);
    }
}
