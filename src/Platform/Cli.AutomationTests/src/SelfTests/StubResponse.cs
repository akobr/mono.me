namespace _42.Platform.Cli.AutomationTests.SelfTests;

// What StubApi answers to a request.
internal sealed record StubResponse(int Status, string Body)
{
    public static StubResponse NotFound { get; } = new(404, """{ "Message": "not in the stub" }""");

    // Headers besides Content-Type, Content-Length and Connection.
    public IReadOnlyDictionary<string, string> Headers { get; init; } = new Dictionary<string, string>();

    public static StubResponse Json(string body) => new(200, body);
}
