using Azure.Core;
using Azure.Core.Pipeline;

namespace _42.Crumble.Volume.AzureStorageBlobs.IntegrationTests;

/// <summary>Asks for two blobs in a page, so that a few blobs are enough for a listing with several pages.</summary>
internal sealed class SmallPages : HttpPipelineSynchronousPolicy
{
    public override void OnSendingRequest(HttpMessage message)
    {
        if (message.Request.Uri.Query.Contains("comp=list", StringComparison.Ordinal))
        {
            message.Request.Uri.AppendQuery("maxresults", "2");
        }
    }
}
