using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Moq;
using Shouldly;
using Xunit;

namespace _42.Crumble.Runtime.Orleans.UnitTests;

/// <summary>Each volume is in one store, and its clients come from there.</summary>
public class VolumeMapTests
{
    private static readonly ServiceProviderOptions Strict = new() { ValidateOnBuild = true, ValidateScopes = true };

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_client_comes_from_the_store_of_its_volume(bool isCrumbleFirst)
    {
        var collection = new ServiceCollection().AddLogging();
        _ = isCrumbleFirst ? AddStores(collection.AddCrumble()) : AddStores(collection).AddCrumble();
        await using var services = collection.BuildServiceProvider(Strict);
        await using var crumb = services.CreateAsyncScope();

        Should.NotThrow(() => services.GetRequiredService<IStartupValidator>().Validate());
        crumb.ServiceProvider.GetRequiredService<IVolumeClient>().ShouldBeOfType<FirstClient>();
        var factory = services.GetRequiredService<IVolumeClientFactory>();
        factory.CreateClient(new OrleansCrumbExecutionContext(), InVolume("a")).ShouldBeOfType<FirstClient>();
        factory.CreateClient(new OrleansCrumbExecutionContext(), InVolume("b")).ShouldBeOfType<SecondClient>();
        factory.CreateClient(StartedBy("b")).ShouldBeOfType<SecondClient>();

        static IServiceCollection AddStores(IServiceCollection services)
        {
            services.AddVolumeStore<First>("first").Configure(static map =>
            {
                map.Add(new VolumeRegistration("default", "first"));
                map.Add(new VolumeRegistration("a", "first"));
                map.Add(new VolumeRegistration("a", "first"));
            });
            services.AddVolumeStore<Second>("second").Configure(static map => map.Add(new VolumeRegistration("b", "second")));
            return services;
        }
    }

    [Fact]
    public void A_volume_that_is_not_registered_has_no_client()
    {
        var services = new ServiceCollection().AddLogging().AddCrumble();
        services.AddVolumeStore<First>("first").Configure(static map => map.Add(new VolumeRegistration("a", "first")));
        using var provider = services.BuildServiceProvider(Strict);
        using var crumb = provider.CreateScope();

        Should.Throw<InvalidOperationException>(() => crumb.ServiceProvider.GetRequiredService<IVolumeClient>())
            .Message.ShouldStartWith("The volume 'default' has no store.");
        Should.Throw<InvalidOperationException>(() => provider.GetRequiredService<IVolumeClientFactory>().CreateClient(new OrleansCrumbExecutionContext(), InVolume("A")))
            .Message.ShouldStartWith("The volume 'A' has no store.");
    }

    [Fact]
    public void One_store_can_have_all_volumes_also_when_some_are_named()
    {
        var services = new ServiceCollection().AddLogging().AddCrumble();
        services.AddVolumeStore<First>("first").Configure(static map =>
        {
            map.StoreOfAll = "first";
            map.Add(new VolumeRegistration("a", "first"));
        });
        using var provider = services.BuildServiceProvider(Strict);

        Should.NotThrow(() => provider.GetRequiredService<IStartupValidator>().Validate());
        provider.GetRequiredService<IVolumeClientFactory>().CreateClient(new OrleansCrumbExecutionContext(), InVolume("any")).ShouldBeOfType<FirstClient>();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_volume_in_two_stores_stops_the_start_of_the_host(bool isStoreOfAll)
    {
        var services = new ServiceCollection().AddLogging().AddCrumble();
        services.AddVolumeStore<First>("first").Configure(map =>
        {
            map.Add(new VolumeRegistration("fine", "second"));

            if (isStoreOfAll)
            {
                map.StoreOfAll = "first";
            }
            else
            {
                map.Add(new VolumeRegistration("scans", "first"));
            }
        });
        services.AddVolumeStore<Second>("second").Configure(static map => map.Add(new VolumeRegistration("scans", "second")));
        services.Configure<EventRegistryOptions>(static registry =>
        {
            registry.RegisterEvent(CreateEvent("Tests.One", "scans", "a/*"));
            registry.RegisterEvent(CreateEvent("Tests.One", "scans", "b/*"));
            registry.RegisterEvent(CreateEvent("Tests.Two", "scans", null));
            registry.RegisterEvent(CreateEvent("Tests.Other", null, null));
        });
        using var provider = services.BuildServiceProvider(Strict);

        var failure = Should.Throw<OptionsValidationException>(() => provider.GetRequiredService<IStartupValidator>().Validate());

        failure.Failures.Count().ShouldBe(isStoreOfAll ? 2 : 1);
        failure.Failures.Last().ShouldStartWith("The volume 'scans' is in more than one place: first and second. It is the volume of an event of 'Tests.One' and 'Tests.Two'. Register");
    }

    [Fact]
    public void A_volume_with_two_folders_stops_the_start_of_the_host()
    {
        var services = new ServiceCollection();
        services.AddVolumeMap().Configure(static map =>
        {
            map.Add(new VolumeRegistration("once", "files", "/a"));
            map.Add(new VolumeRegistration("once", "files", "/a"));
            map.Add(new VolumeRegistration("scans", "files", "/a"));
            map.Add(new VolumeRegistration("scans", "files", "/b"));
        });
        using var provider = services.BuildServiceProvider(Strict);

        Should.Throw<OptionsValidationException>(() => provider.GetRequiredService<IStartupValidator>().Validate())
            .Failures.ShouldHaveSingleItem().ShouldStartWith("The volume 'scans' is in more than one place: files (/a) and files (/b). Register");
    }

    /// <summary>An event without a key is one of the default volume, and the message names its crumb too.</summary>
    [Fact]
    public void The_crumbs_of_the_default_volume_are_named()
    {
        var services = new ServiceCollection().AddLogging().AddCrumble();
        services.AddVolumeMap().Configure(static map =>
        {
            map.Add(new VolumeRegistration("default", "files", "/a"));
            map.Add(new VolumeRegistration("default", "files", "/b"));
        });
        services.Configure<EventRegistryOptions>(static registry => registry.RegisterEvent(CreateEvent("Tests.One", volume: null, filter: null)));
        using var provider = services.BuildServiceProvider(Strict);

        Should.Throw<OptionsValidationException>(() => provider.GetRequiredService<IStartupValidator>().Validate())
            .Message.ShouldContain("It is the volume of an event of 'Tests.One'.");
    }

    /// <summary>For example in a client of the cluster, which runs no crumbs.</summary>
    [Fact]
    public void A_host_without_crumbs_checks_its_volumes_too()
    {
        var services = new ServiceCollection();
        services.AddVolumeStore<First>("first").Configure(static map => map.Add(new VolumeRegistration("a", "first")));
        services.AddVolumeStore<Second>("second").Configure(static map => map.Add(new VolumeRegistration("a", "second")));
        using var provider = services.BuildServiceProvider(Strict);

        Should.Throw<OptionsValidationException>(() => provider.GetRequiredService<IStartupValidator>().Validate())
            .Message.ShouldStartWith("The volume 'a' is in more than one place: first and second. Register");
    }

    [Fact]
    public void A_factory_of_the_application_that_comes_last_has_all_volumes()
    {
        var services = new ServiceCollection().AddLogging().AddCrumble();
        services.AddVolumeStore<First>("first").Configure(static map => map.Add(new VolumeRegistration("a", "first")));
        services.AddSingleton<IVolumeClientFactory, NullVolumeClientFactory>();
        using var provider = services.BuildServiceProvider(Strict);
        using var crumb = provider.CreateScope();

        crumb.ServiceProvider.GetRequiredService<IVolumeClient>().ShouldBeOfType<NullVolumeClient>();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void A_volume_needs_a_key(string? volumeKey)
    {
        Should.Throw<ArgumentException>(() => new VolumeMap().Add(new VolumeRegistration(volumeKey!, "first")));
    }

    private static IVolumeContext InVolume(string volumeKey) => Mock.Of<IVolumeContext>(volume => volume.VolumeKey == volumeKey);

    private static ICrumbExecutionContext StartedBy(string volumeKey)
    {
        var context = new OrleansCrumbExecutionContext();
        context.Properties[VolumeKeys.PropertyName] = volumeKey;
        return context;
    }

    private static EventModel<VolumeEventAttribute, string> CreateEvent(string crumb, string? volume, string? filter) => new()
    {
        CrumbKey = crumb,
        Event = new VolumeEventAttribute { VolumeKey = volume, PathFilter = filter },
        Executor = static (_, _) => Task.CompletedTask,
    };

    private sealed class FirstClient : NullVolumeClient;

    private sealed class SecondClient : NullVolumeClient;

    private sealed class First : IVolumeClientFactory
    {
        public IVolumeClient CreateClient(ICrumbExecutionContext crumbContext, IVolumeContext? volumeContext = null) => new FirstClient();
    }

    private sealed class Second : IVolumeClientFactory
    {
        public IVolumeClient CreateClient(ICrumbExecutionContext crumbContext, IVolumeContext? volumeContext = null) => new SecondClient();
    }
}
