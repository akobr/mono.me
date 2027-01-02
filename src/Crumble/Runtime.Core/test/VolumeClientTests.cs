using Microsoft.Extensions.DependencyInjection;
using Moq;
using Shouldly;
using Xunit;

namespace _42.Crumble.Runtime.Core.UnitTests;

/// <summary>The volume clients that <c>AddCrumbleCore()</c> gives to a crumb.</summary>
public class VolumeClientTests
{
    private static readonly ServiceProviderOptions Strict = new() { ValidateOnBuild = true, ValidateScopes = true };

    /// <summary>With a client that does nothing, a crumb would lose what it writes and miss what is there.</summary>
    [Fact]
    public void Without_a_store_no_crumb_gets_a_client()
    {
        using var services = new ServiceCollection().AddLogging().AddScoped<Service>().AddCrumbleCore().BuildServiceProvider(Strict);
        using var scope = services.CreateScope();

        Should.Throw<InvalidOperationException>(() => scope.ServiceProvider.GetRequiredService<IVolumeClient>()).Message.ShouldContain("AddBlobVolumes()");
        Should.Throw<InvalidOperationException>(() => scope.ServiceProvider.GetRequiredService<IVolumeClient<Folder>>()).Message.ShouldContain("AddBlobVolumes()");
    }

    [Fact]
    public async Task An_application_can_choose_to_store_nothing()
    {
        await using var services = new ServiceCollection().AddCrumbleCore().AddSingleton<IVolumeClientFactory, NullVolumeClientFactory>().BuildServiceProvider();
        await using var scope = services.CreateAsyncScope();
        var volume = scope.ServiceProvider.GetRequiredService<IVolumeClient>();

        await volume.WriteModel("a", 42, TestContext.Current.CancellationToken);

        (await volume.GetContent("a", TestContext.Current.CancellationToken)).ShouldBeNull();
        (await volume.GetModel<int?>("a", TestContext.Current.CancellationToken)).ShouldBeNull();
        (await volume.GetItems(string.Empty, TestContext.Current.CancellationToken).AnyAsync(TestContext.Current.CancellationToken)).ShouldBeFalse();
    }

    /// <summary>It would keep the volume and the folder of the first crumb for all others.</summary>
    [Fact]
    public void A_singleton_cannot_take_a_client()
    {
        var plain = new ServiceCollection().AddLogging().AddCrumbleCore().AddSingleton<Holder<IVolumeClient>>();
        var typed = new ServiceCollection().AddLogging().AddCrumbleCore().AddSingleton<Holder<IVolumeClient<Folder>>>();

        Should.Throw<AggregateException>(() => plain.BuildServiceProvider(Strict)).Message.ShouldContain("Cannot consume scoped service");
        Should.Throw<AggregateException>(() => typed.BuildServiceProvider(Strict)).Message.ShouldContain("Cannot consume scoped service");
    }

    [Fact]
    public void A_client_of_the_application_stays()
    {
        var own = Mock.Of<IVolumeClient>();
        using var services = new ServiceCollection().AddSingleton(own).AddCrumbleCore().BuildServiceProvider();

        services.GetRequiredService<IVolumeClient>().ShouldBeSameAs(own);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_context_of_a_volume_uses_the_services_of_the_crumb(bool isRegistered)
    {
        var volumes = new List<IVolumeContext?>();
        var store = new Mock<IVolumeClientFactory>();
        store.Setup(it => it.CreateClient(It.IsAny<ICrumbExecutionContext>(), Capture.In(volumes))).Returns(Mock.Of<IVolumeClient>());
        var collection = new ServiceCollection().AddSingleton(store.Object).AddScoped<Service>().AddCrumbleCore();

        if (isRegistered)
        {
            collection.AddScoped<Folder>();
        }

        using var services = collection.BuildServiceProvider(validateScopes: true);
        using var scope = services.CreateScope();

        scope.ServiceProvider.GetRequiredService<IVolumeClient<Folder>>();
        scope.ServiceProvider.GetRequiredService<IVolumeClient>();

        volumes.Count.ShouldBe(2);
        volumes[0].ShouldBeOfType<Folder>().Service.ShouldBeSameAs(scope.ServiceProvider.GetRequiredService<Service>());
        ReferenceEquals(volumes[0], scope.ServiceProvider.GetService<Folder>()).ShouldBe(isRegistered);
        volumes[1].ShouldBeNull();
    }

    /// <summary>The container does not see this cycle. Without a check, the crumb never starts and nobody learns why.</summary>
    [Fact(Timeout = 30_000)]
    public async Task A_context_that_needs_its_own_client_is_refused()
    {
        await using var services = new ServiceCollection()
            .AddSingleton<IVolumeClientFactory, NullVolumeClientFactory>()
            .AddLogging()
            .AddCrumbleCore()
            .AddScoped<Store>()
            .AddScoped<StoreFolder>()
            .AddScoped<Service>()
            .BuildServiceProvider(Strict);
        await using var scope = services.CreateAsyncScope();

        // on another thread, because the timeout of a test cannot stop a thread that waits
        var cancellation = TestContext.Current.CancellationToken;
        var self = await Task.Run(() => Should.Throw<InvalidOperationException>(() => ActivatorUtilities.CreateInstance<SelfFolder>(scope.ServiceProvider)), cancellation);
        var store = await Task.Run(() => Should.Throw<InvalidOperationException>(() => scope.ServiceProvider.GetRequiredService<Store>()), cancellation);

        self.Message.ShouldContain("IVolumeClient<SelfFolder>");
        store.Message.ShouldContain("IVolumeClient<StoreFolder>");
        await Task.Run(() => scope.ServiceProvider.GetRequiredService<IVolumeClient<OtherFolder>>().ShouldNotBeNull(), cancellation);
    }

    [Fact]
    public async Task A_typed_client_passes_all_calls_on()
    {
        var cancellation = TestContext.Current.CancellationToken;
        using var content = new MemoryStream();
        var items = AsyncEnumerable.Empty<string>();
        var client = new Mock<IVolumeClient>(MockBehavior.Strict);
        client.Setup(it => it.GetContent("a", cancellation)).ReturnsAsync(content);
        client.Setup(it => it.GetModel<int?>("b", cancellation)).ReturnsAsync(1);
        client.Setup(it => it.WriteContent("c", content, cancellation)).Returns(Task.CompletedTask);
        client.Setup(it => it.WriteModel("d", 2, cancellation)).Returns(Task.CompletedTask);
        client.Setup(it => it.GetItems("e", cancellation)).Returns(items);
        var store = Mock.Of<IVolumeClientFactory>(it => it.CreateClient(It.IsAny<ICrumbExecutionContext>(), It.IsAny<IVolumeContext>()) == client.Object);
        await using var services = new ServiceCollection().AddSingleton(store).AddScoped<Service>().AddCrumbleCore().BuildServiceProvider();
        await using var scope = services.CreateAsyncScope();
        var typed = scope.ServiceProvider.GetRequiredService<IVolumeClient<Folder>>();

        await typed.WriteContent("c", content, cancellation);
        await typed.WriteModel("d", 2, cancellation);

        (await typed.GetContent("a", cancellation)).ShouldBeSameAs(content);
        (await typed.GetModel<int?>("b", cancellation)).ShouldBe(1);
        typed.GetItems("e", cancellation).ShouldBeSameAs(items);
        client.VerifyAll();
    }

    [Theory]
    [InlineData(null, null, "default")]
    [InlineData(null, "scans", "scans")]
    [InlineData("invoices", "scans", "invoices")]
    [InlineData("default", "scans", "default")]
    [InlineData("invoices", null, "invoices")]
    public void A_crumb_works_in_the_volume_it_names_or_in_the_one_that_started_its_chain(string? named, string? started, string expected)
    {
        var context = new CrumbExecutionContext();

        if (started is not null)
        {
            context.Properties[VolumeKeys.PropertyName] = started;
        }

        context.GetVolumeKey(Mock.Of<IVolumeContext>(volume => volume.VolumeKey == named)).ShouldBe(expected);
        context.GetVolumeKey().ShouldBe(started ?? "default");
    }

    public sealed class Service;

    public sealed class Folder(Service service) : IVolumeContext
    {
        public Service Service { get; } = service;

        public string? VolumeKey => null;

        public string? RootPath => null;
    }

    /// <summary>Looks like <c>ILogger&lt;T&gt;</c>, but the client needs the class first.</summary>
    public sealed class SelfFolder(IVolumeClient<SelfFolder> volume) : IVolumeContext
    {
        public IVolumeClient Volume { get; } = volume;

        public string? VolumeKey => null;

        public string? RootPath => null;
    }

    public sealed class Store(IVolumeClient<StoreFolder> volume)
    {
        public IVolumeClient Volume { get; } = volume;
    }

    public sealed class StoreFolder(Store store) : IVolumeContext
    {
        public Store Store { get; } = store;

        public string? VolumeKey => null;

        public string? RootPath => null;
    }

    /// <summary>No cycle: it needs the client of another context.</summary>
    public sealed class OtherFolder(IVolumeClient<Folder> volume) : IVolumeContext
    {
        public IVolumeClient Volume { get; } = volume;

        public string? VolumeKey => null;

        public string? RootPath => null;
    }

    public sealed class Holder<TClient>(TClient client)
    {
        public TClient Client { get; } = client;
    }
}
