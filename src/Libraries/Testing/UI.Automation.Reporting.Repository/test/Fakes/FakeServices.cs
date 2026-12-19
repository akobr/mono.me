namespace _42.Testing.UI.Automation.Reporting.Repository.UnitTests.Fakes;

// The services a provider gets, by type: what a test puts in, and nothing else.
internal sealed class FakeServices : IServiceProvider
{
    private readonly Dictionary<Type, object> services = [];

    public FakeServices With<TService>(TService service)
        where TService : class
    {
        services[typeof(TService)] = service;
        return this;
    }

    public object? GetService(Type serviceType)
    {
        return services.GetValueOrDefault(serviceType);
    }
}
