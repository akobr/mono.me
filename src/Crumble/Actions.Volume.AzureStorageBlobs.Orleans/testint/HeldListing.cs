using Azure.Core;
using Azure.Core.Pipeline;

namespace _42.Crumble.Actions.Volume.AzureStorageBlobs.Orleans.IntegrationTests;

/// <summary>A storage that does not answer when the second page of a volume is listed. Only the client can give up.</summary>
internal sealed class HeldListing(string volume) : HttpPipelinePolicy
{
    private readonly TaskCompletionSource _asked = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Gets a task that completes when the page is asked for.</summary>
    public Task Asked => _asked.Task;

    public override async ValueTask ProcessAsync(HttpMessage message, ReadOnlyMemory<HttpPipelinePolicy> pipeline)
    {
        var uri = message.Request.Uri.ToUri();

        if (uri.AbsolutePath.EndsWith($"/{volume}") && uri.Query.Contains("comp=list") && uri.Query.Contains("marker="))
        {
            _asked.TrySetResult();
            await Task.Delay(Timeout.Infinite, message.CancellationToken);
        }

        await ProcessNextAsync(message, pipeline);
    }

    public override void Process(HttpMessage message, ReadOnlyMemory<HttpPipelinePolicy> pipeline) => throw new NotSupportedException();
}
