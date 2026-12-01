using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Tokens;

namespace _42.Platform.Exhibition.Director.Visitors;

// AuthKit publishes a bare key set, not the metadata of OpenID: the address is the key set itself.
internal sealed class VisitorKeySetRetriever : IConfigurationRetriever<JsonWebKeySet>
{
    public async Task<JsonWebKeySet> GetConfigurationAsync(string address, IDocumentRetriever retriever, CancellationToken cancel)
    {
        var document = await retriever.GetDocumentAsync(address, cancel);
        return new JsonWebKeySet(document);
    }
}
