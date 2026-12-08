namespace _42.Platform.Storyteller;

// The host of a request resolved to no public address, so PublicAddressConnector did not connect. The handler wraps it in
// its own HttpRequestException, whose inner exception this is.
public sealed class PublicAddressRefusedException : HttpRequestException
{
    public PublicAddressRefusedException(string host)
        : base(HttpRequestError.ConnectionError, $"The host {host} has no public address.")
    {
        Host = host;
    }

    public string Host { get; }
}
