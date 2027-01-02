using Azure.Core;
using Azure.Core.Pipeline;

namespace _42.Crumble.Events.Message.AzureStorageQueue.IntegrationTests;

/// <summary>Holds the answer with the first message back, so that a test can do something while it is on its way.</summary>
internal sealed class LateAnswer : HttpPipelinePolicy
{
    private readonly TaskCompletionSource _sent = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _arrival = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Ends when the storage has given a message away.</summary>
    public Task Sent => _sent.Task;

    public void Arrive() => _arrival.SetResult();

    public override void Process(HttpMessage message, ReadOnlyMemory<HttpPipelinePolicy> pipeline) => throw new NotSupportedException();

    public override async ValueTask ProcessAsync(HttpMessage message, ReadOnlyMemory<HttpPipelinePolicy> pipeline)
    {
        await ProcessNextAsync(message, pipeline);

        if (message.Request.Method == RequestMethod.Get && message.Response.Content.ToString().Contains("<MessageText>"))
        {
            _sent.TrySetResult();
            await _arrival.Task.WaitAsync(message.CancellationToken);
        }
    }
}
