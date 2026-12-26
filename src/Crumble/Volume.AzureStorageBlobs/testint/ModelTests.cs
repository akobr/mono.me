using System.Text.Json;
using System.Text.Json.Serialization;
using Azure.Storage.Blobs;
using Shouldly;
using Xunit;

namespace _42.Crumble.Volume.AzureStorageBlobs.IntegrationTests;

public partial class ModelTests(AzuriteFixture azurite)
{
    private static readonly Invoice Paid = new("2026-1", 12.5m, new DateOnly(2026, 12, 26));

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_model_is_JSON_that_other_programs_can_read()
    {
        var container = await azurite.CreateContainerAsync();
        var volume = azurite.Open(container.Name);

        await volume.WriteModel("a.json", new Invoice("old", 1_000_000, default), Cancellation);
        await volume.WriteModel("a.json", Paid, Cancellation);

        (await volume.GetModel<Invoice>("a.json", Cancellation)).ShouldBe(Paid);
        var blob = (await container.GetBlobClient("a.json").DownloadContentAsync(Cancellation)).Value;
        blob.Content.ToString().ShouldBe("""{"id":"2026-1","total":12.5,"paidOn":"2026-12-26"}""");
        blob.Details.ContentType.ShouldBe("application/json");
    }

    [Theory]
    [InlineData("""{"Id":"2026-1","TOTAL":12.5,"paidOn":"2026-12-26","more":1}""")]
    [InlineData("\uFEFF{\"id\":\"2026-1\",\"total\":12.5,\"paidOn\":\"2026-12-26\"}\n")]
    public async Task A_model_of_another_program_can_be_read(string json)
    {
        var container = await azurite.CreateContainerAsync();
        await container.UploadBlobAsync("a.json", BinaryData.FromString(json), Cancellation);

        (await azurite.Open(container.Name).GetModel<Invoice>("a.json", Cancellation)).ShouldBe(Paid);
    }

    [Fact]
    public async Task A_missing_model_is_the_default_of_its_type()
    {
        var volume = azurite.Open((await azurite.CreateContainerAsync()).Name);

        (await volume.GetModel<Invoice>("missing", Cancellation)).ShouldBeNull();
        (await volume.GetModel<int?>("missing", Cancellation)).ShouldBeNull();
        (await volume.GetModel<int>("missing", Cancellation)).ShouldBe(0);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("null")]
    [InlineData("""{"total":"many"}""")]
    public async Task Content_that_is_not_the_model_is_an_error(string text)
    {
        var container = await azurite.CreateContainerAsync();
        await container.UploadBlobAsync("a.json", BinaryData.FromString(text), Cancellation);
        var volume = azurite.Open(container.Name);

        await Should.ThrowAsync<JsonException>(() => volume.GetModel<Invoice>("a.json", Cancellation));
    }

    [Fact]
    public async Task A_type_with_a_value_for_the_JSON_null_gets_it()
    {
        var container = await azurite.CreateContainerAsync();
        await container.UploadBlobAsync("a.json", BinaryData.FromString("null"), Cancellation);
        var volume = azurite.Open(container.Name);

        (await volume.GetModel<JsonElement>("a.json", Cancellation)).ValueKind.ShouldBe(JsonValueKind.Null);
        (await volume.GetModel<JsonElement>("missing", Cancellation)).ValueKind.ShouldBe(JsonValueKind.Undefined);
    }

    [Fact]
    public async Task A_model_that_cannot_be_serialised_leaves_the_old_one()
    {
        var volume = azurite.Open((await azurite.CreateContainerAsync()).Name);
        await volume.WriteModel("a.json", Paid, Cancellation);

        await Should.ThrowAsync<InvalidOperationException>(() => volume.WriteModel("a.json", new Broken(), Cancellation));

        (await volume.GetModel<Invoice>("a.json", Cancellation)).ShouldBe(Paid);
    }

    /// <summary>The options of a context know its models without reflection, and have the context's own names.</summary>
    [Fact]
    public async Task An_application_chooses_the_JSON()
    {
        var container = await azurite.CreateContainerAsync();
        var volume = azurite.Open(container.Name, configure: static settings => settings.SerializerOptions = InvoiceJson.Default.Options);

        await volume.WriteModel("a.json", Paid, Cancellation);

        (await volume.GetModel<Invoice>("a.json", Cancellation)).ShouldBe(Paid);
        (await container.GetBlobClient("a.json").DownloadContentAsync(Cancellation)).Value.Content.ToString().ShouldContain("\"paid_on\"");
        await Should.ThrowAsync<NotSupportedException>(() => volume.WriteModel("b.json", new Broken(), Cancellation));
    }

    public sealed record Invoice(string Id, decimal Total, DateOnly PaidOn);

    public sealed class Broken
    {
        public string Id => "2026-2";

        public string Total => throw new InvalidOperationException("why");
    }

    [JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower)]
    [JsonSerializable(typeof(Invoice))]
    private sealed partial class InvoiceJson : JsonSerializerContext;
}
