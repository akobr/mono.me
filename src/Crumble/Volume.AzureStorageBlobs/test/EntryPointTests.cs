using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Shouldly;
using Xunit;

namespace _42.Crumble.Volume.AzureStorageBlobs.UnitTests;

public class EntryPointTests
{
    private static readonly ServiceProviderOptions Strict = new() { ValidateOnBuild = true, ValidateScopes = true };

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task One_call_is_enough_before_or_after_AddCrumble(bool isFirst)
    {
        var account = new TestAccount();
        var collection = new ServiceCollection().AddLogging().AddSingleton(account.Blobs);
        _ = isFirst ? collection.AddBlobVolumes().AddCrumble() : collection.AddCrumble().AddBlobVolumes();
        await using var services = collection.BuildServiceProvider(Strict);
        await using var crumb = services.CreateAsyncScope();

        await crumb.ServiceProvider.GetRequiredService<IVolumeClient>().GetContent("in/a.txt", TestContext.Current.CancellationToken);

        account.Requests.ShouldBe(["/default/in/a.txt"]);
    }

    [Fact]
    public async Task An_application_can_name_its_volumes()
    {
        var account = new TestAccount();
        await using var services = new ServiceCollection()
            .AddLogging()
            .AddSingleton(account.Blobs)
            .AddCrumble()
            .AddBlobVolume("invoices")
            .AddBlobVolume("default")
            .AddBlobVolume("default")
            .BuildServiceProvider(Strict);
        await using var crumb = services.CreateAsyncScope();

        await crumb.ServiceProvider.GetRequiredService<IVolumeClient>().GetContent("in/a.txt", TestContext.Current.CancellationToken);

        account.Requests.ShouldBe(["/default/in/a.txt"]);
        Should.NotThrow(() => services.GetRequiredService<IStartupValidator>().Validate());
    }

    [Fact]
    public void A_name_that_no_container_can_have_is_refused_in_the_call()
    {
        Should.Throw<ArgumentException>(static () => new ServiceCollection().AddBlobVolume("My_Invoices"))
            .Message.ShouldStartWith("The volume 'My_Invoices' cannot be the name of an Azure Storage container");
    }

    [Fact]
    public void A_host_without_the_client_of_Azure_is_not_built()
    {
        Should.Throw<AggregateException>(static () => new ServiceCollection().AddLogging().AddCrumble().AddBlobVolumes().BuildServiceProvider(Strict))
            .Message.ShouldContain("BlobServiceClient");
    }

    [Theory]
    [InlineData("")]
    [InlineData("in")]
    [InlineData("Invoices")]
    [InlineData("my_invoices")]
    [InlineData("a--b")]
    [InlineData("../invoices")]
    [InlineData("invoices/2026")]
    public void A_volume_that_cannot_be_a_container_is_refused(string volumeKey)
    {
        var account = new TestAccount();

        Should.Throw<InvalidOperationException>(() => account.Open(volumeKey))
            .Message.ShouldStartWith($"The volume '{volumeKey}' cannot be the name of an Azure Storage container");
    }

    /// <summary>The SDK takes the account for the container here, and would open blobs in a container with the name of their first folder.</summary>
    [Fact]
    public void An_address_that_the_SDK_reads_wrongly_is_refused_without_its_secret()
    {
        var account = new TestAccount("http://user:secret@storage.example:41000/devstoreaccount1?sig=secret");

        var message = Should.Throw<InvalidOperationException>(() => account.Open("invoices")).Message;

        message.ShouldContain("'http://storage.example:41000/devstoreaccount1'");
        message.ShouldNotContain("secret");
    }

    [Theory]
    [InlineData("http://127.0.0.1:41000/devstoreaccount1")]
    [InlineData("http://storage.example:10000/devstoreaccount1")]
    [InlineData("https://files.example")]
    public async Task Other_addresses_are_fine(string address)
    {
        var account = new TestAccount(address);

        await account.Open("invoices").GetContent("in/a.txt", TestContext.Current.CancellationToken);

        account.Requests.Single().ShouldEndWith("/invoices/in/a.txt");
    }
}
