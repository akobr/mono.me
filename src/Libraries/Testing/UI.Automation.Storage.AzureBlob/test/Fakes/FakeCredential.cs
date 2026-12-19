using Azure.Core;

namespace _42.Testing.UI.Automation.Storage.AzureBlob.UnitTests.Fakes;

// A token credential that gives Token for an hour, and counts the scopes it was asked for.
internal sealed class FakeCredential : TokenCredential
{
    public const string Token = "fake-access-token";

    public List<string> Scopes { get; } = [];

    public override AccessToken GetToken(TokenRequestContext requestContext, CancellationToken cancellationToken)
    {
        Scopes.AddRange(requestContext.Scopes);
        return new AccessToken(Token, DateTimeOffset.UtcNow.AddHours(1));
    }

    public override ValueTask<AccessToken> GetTokenAsync(TokenRequestContext requestContext, CancellationToken cancellationToken)
    {
        return ValueTask.FromResult(GetToken(requestContext, cancellationToken));
    }
}
