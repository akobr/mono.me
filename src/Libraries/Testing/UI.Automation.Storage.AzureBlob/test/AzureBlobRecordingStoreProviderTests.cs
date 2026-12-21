using System.Text;
using _42.Testing.UI.Automation.Storage.AzureBlob.UnitTests.Fakes;

namespace _42.Testing.UI.Automation.Storage.AzureBlob.UnitTests;

public sealed class AzureBlobRecordingStoreProviderTests
{
    private const string Signature = "c2VjcmV0LXNpZ25hdHVyZQ%3D%3D";

    // A made-up account key: base64, as a connection string needs, of nothing secret.
    private static readonly string AccountKey = Convert.ToBase64String(Encoding.UTF8.GetBytes("not-a-key-of-any-storage-account"));

    private static readonly string ConnectionString = $"DefaultEndpointsProtocol=https;AccountName={FakeBlobService.Account};AccountKey={AccountKey};EndpointSuffix=core.windows.net";

    private readonly FakeBlobService service = new("recordings", "other");

    [Fact]
    public void Kind_IsAzureBlob_TheKindTheRuntimeNames()
    {
        AzureBlobRecordingStoreProvider.Instance.Kind.ShouldBe("AzureBlob");
        AzureBlobRecordingStore.StoreKind.ShouldBe("AzureBlob");
    }

    [Fact]
    public async Task ContainerUrl_SignsInWithTheGivenCredential()
    {
        var credential = new FakeCredential();
        var store = Stores.Provider(service, credential).Create(new FakeServices(), Stores.Section(("ContainerUrl", Stores.ContainerUrl)));

        await store.PutAsync("SCH-TYP-06/case.webm", Text("video"), "video/webm", TestContext.Current.CancellationToken);

        store.Kind.ShouldBe("AzureBlob");
        store.ShouldBeOfType<AzureBlobRecordingStore>().Location.ShouldBe(Stores.ContainerUrl);
        service.Requests.ShouldHaveSingleItem().Header("Authorization").ShouldBe($"Bearer {FakeCredential.Token}");
        credential.Scopes.ShouldContain("https://storage.azure.com/.default");
        service.Find("recordings", "SCH-TYP-06/case.webm").ShouldNotBeNull();
    }

    [Fact]
    public async Task ContainerUrl_SignsInWithTheServicesCredential_WhenNoneIsGiven()
    {
        var credential = new FakeCredential();
        var store = Stores.Provider(service).Create(new FakeServices(credential), Stores.Section(("ContainerUrl", Stores.ContainerUrl)));

        await store.ListAsync(string.Empty, TestContext.Current.CancellationToken);

        service.Requests.ShouldHaveSingleItem().Header("Authorization").ShouldBe($"Bearer {FakeCredential.Token}");
        credential.Scopes.ShouldNotBeEmpty();
    }

    [Fact]
    public async Task ContainerUrl_WithASas_UsesTheSasAlone()
    {
        var credential = new FakeCredential();
        var store = Stores.Provider(service, credential).Create(new FakeServices(), Stores.Section(("ContainerUrl", $"{Stores.ContainerUrl}?sv=2025-11-05&sp=rcwl&sig={Signature}")));

        await store.PutAsync("SCH-TYP-06/case.webm", Text("video"), "video/webm", TestContext.Current.CancellationToken);

        var put = service.Requests.ShouldHaveSingleItem();
        put.Header("Authorization").ShouldBeNull();
        put.Query("sig").ShouldBe(Uri.UnescapeDataString(Signature));
        credential.Scopes.ShouldBeEmpty();
        store.ShouldBeOfType<AzureBlobRecordingStore>().Location.ShouldBe(Stores.ContainerUrl);
    }

    // The services' credential may need a sign-in that this machine does not have, and these settings need none.
    [Fact]
    public void Create_DoesNotAskTheServicesForACredential_WithASasOrAConnectionString()
    {
        var provider = Stores.Provider(service);

        provider.Create(new RefusingServices(), Stores.Section(("ContainerUrl", $"{Stores.ContainerUrl}?sig={Signature}"))).ShouldNotBeNull();
        provider.Create(new RefusingServices(), Stores.Section(("ConnectionString", ConnectionString), ("ContainerUrl", Stores.ContainerUrl))).ShouldNotBeNull();
        Should.Throw<InvalidOperationException>(() => provider.Create(new RefusingServices(), Stores.Section(("ContainerUrl", Stores.ContainerUrl))))
            .Message.ShouldBe("No sign-in here.");
    }

    [Fact]
    public async Task ConnectionString_SignsWithTheAccountKey_InTheContainerItNames()
    {
        var store = Stores.Provider(service).Create(new FakeServices(), Stores.Section(("ConnectionString", ConnectionString), ("Container", "other")));

        await store.PutAsync("SCH-TYP-06/case.webm", Text("video"), "video/webm", TestContext.Current.CancellationToken);

        var put = service.Requests.ShouldHaveSingleItem();
        put.Uri.AbsolutePath.ShouldBe("/other/SCH-TYP-06/case.webm");
        put.Header("Authorization").ShouldNotBeNull().ShouldStartWith($"SharedKey {FakeBlobService.Account}:");
        service.Find("other", "SCH-TYP-06/case.webm").ShouldNotBeNull();
    }

    [Fact]
    public async Task ConnectionString_TakesTheContainerOfContainerUrl_WithoutContainer()
    {
        var store = Stores.Provider(service, new FakeCredential()).Create(new FakeServices(), Stores.Section(("ConnectionString", ConnectionString), ("ContainerUrl", Stores.ContainerUrl)));

        await store.ListAsync(string.Empty, TestContext.Current.CancellationToken);

        var list = service.Requests.ShouldHaveSingleItem();
        list.Uri.AbsolutePath.ShouldBe("/recordings");
        list.Header("Authorization").ShouldNotBeNull().ShouldStartWith("SharedKey ");
    }

    [Theory]
    [InlineData(null, null, null, "Recording:Store:AzureBlob:ContainerUrl (with DefaultAzureCredential, or a SAS in its query) or Recording:Store:AzureBlob:ConnectionString (only in the user secrets or UITESTS_Recording__Store__AzureBlob__ConnectionString) is required.")]
    [InlineData("recordings", null, null, "Recording:Store:AzureBlob:ContainerUrl must be an absolute http or https URL; it is 'recordings'.")]
    [InlineData("ftp://account.blob.core.windows.net/recordings?sig=s3cr3t", null, null, "Recording:Store:AzureBlob:ContainerUrl must be an absolute http or https URL; it is 'ftp://account.blob.core.windows.net/recordings?***'.")]
    [InlineData("https://account.blob.core.windows.net/", null, null, "Recording:Store:AzureBlob:ContainerUrl must be the URL of a container")]
    [InlineData("https://account.blob.core.windows.net/recordings/cli?sig=s3cr3t", null, null, "Recording:Store:AzureBlob:ContainerUrl must be the URL of a container, e.g. https://<account>.blob.core.windows.net/recordings (a folder in it is Recording:Store:Prefix); it is 'https://account.blob.core.windows.net/recordings/cli?***'.")]
    [InlineData("https://account.blob.core.windows.net/Recordings", null, null, "Recording:Store:AzureBlob:ContainerUrl names the container 'Recordings', which is not a container's name")]
    [InlineData("http://account.blob.core.windows.net/recordings", null, null, "Recording:Store:AzureBlob:ContainerUrl must use https with DefaultAzureCredential")]
    [InlineData(null, "UseDevelopmentStorage=true", null, "Recording:Store:AzureBlob:Container (the container's name) is required with Recording:Store:AzureBlob:ConnectionString, unless Recording:Store:AzureBlob:ContainerUrl names the container.")]
    [InlineData(null, "UseDevelopmentStorage=true", "re--cordings", "Recording:Store:AzureBlob:Container 're--cordings' is not a container's name")]
    [InlineData("https://account.blob.core.windows.net/recordings", null, "other", "Recording:Store:AzureBlob:Container 'other' is not the container 'recordings' that Recording:Store:AzureBlob:ContainerUrl names; set one of the two.")]
    public void Create_RefusesSettingsThatNameNoContainer(string? containerUrl, string? connectionString, string? container, string expected)
    {
        var section = Stores.Section(("ContainerUrl", containerUrl), ("ConnectionString", connectionString), ("Container", container));

        var refusal = Should.Throw<InvalidOperationException>(() => Stores.Provider(service, new FakeCredential()).Create(new FakeServices(), section));

        refusal.Message.ShouldStartWith(expected);
        refusal.Message.ShouldNotContain("s3cr3t");
        refusal.Message.ShouldNotContain("UseDevelopmentStorage");
        service.Requests.ShouldBeEmpty();
    }

    [Fact]
    public void Create_AcceptsAnHttpUrlWithASas_OrAConnectionString()
    {
        var provider = Stores.Provider(service, new FakeCredential());

        provider.Create(new FakeServices(), Stores.Section(("ContainerUrl", $"http://127.0.0.1:10000/devstoreaccount1/recordings?sv=2025-11-05&sig={Signature}"))).ShouldNotBeNull();
        provider.Create(new FakeServices(), Stores.Section(("ContainerUrl", "http://127.0.0.1:10000/devstoreaccount1/recordings"), ("ConnectionString", "UseDevelopmentStorage=true"))).ShouldNotBeNull();
        provider.Create(new FakeServices(), Stores.Section(("ConnectionString", "UseDevelopmentStorage=true"), ("Container", "recordings")))
            .ShouldBeOfType<AzureBlobRecordingStore>().Location.ShouldBe("http://127.0.0.1:10000/devstoreaccount1/recordings");
    }

    [Fact]
    public void Create_RefusesAConnectionStringOfNoAccount_WithoutQuotingIt()
    {
        var section = Stores.Section(("ConnectionString", "AccountKey=s3cr3t;Nonsense=yes"), ("Container", "recordings"));

        var refusal = Should.Throw<InvalidOperationException>(() => Stores.Provider(service).Create(new FakeServices(), section));

        refusal.Message.ShouldStartWith("Recording:Store:AzureBlob:ConnectionString is not a connection string of a storage account");
        refusal.Message.ShouldNotContain("s3cr3t");
        refusal.InnerException.ShouldBeNull();
    }

    [Fact]
    public void BindOptions_NamesTheKeysUnderTheSectionsPath()
    {
        var section = new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build().GetSection("Other:AzureBlob");

        var refusal = Should.Throw<InvalidOperationException>(() => AzureBlobRecordingStoreProvider.BindOptions(section));

        refusal.Message.ShouldStartWith("Other:AzureBlob:ContainerUrl (with DefaultAzureCredential");
        refusal.Message.ShouldContain("UITESTS_Other__AzureBlob__ConnectionString");
    }

    [Fact]
    public void Masked_HidesTheQuery()
    {
        AzureBlobStoreOptions.Masked($"{Stores.ContainerUrl}?sv=1&sig={Signature}").ShouldBe($"{Stores.ContainerUrl}?***");
        AzureBlobStoreOptions.Masked(Stores.ContainerUrl).ShouldBe(Stores.ContainerUrl);
    }

    private static MemoryStream Text(string text)
    {
        return new MemoryStream(Encoding.UTF8.GetBytes(text));
    }

    // Services whose credential cannot be made.
    private sealed class RefusingServices : IServiceProvider
    {
        public object? GetService(Type serviceType)
        {
            throw new InvalidOperationException("No sign-in here.");
        }
    }
}
