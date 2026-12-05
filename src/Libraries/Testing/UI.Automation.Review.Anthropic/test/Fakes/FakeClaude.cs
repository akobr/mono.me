using System.Net;
using System.Text;
using System.Text.Json.Nodes;

namespace _42.Testing.UI.Automation.Review.Anthropic.UnitTests.Fakes;

// The Messages API in memory: records each request (its headers and JSON body) and answers with a message whose text
// is Answer, with StopReason and a fixed usage.
internal sealed class FakeClaude : HttpMessageHandler
{
    public List<(HttpRequestMessage Request, JsonNode Body)> Requests { get; } = [];

    public string Answer { get; set; } = "{}";

    public string StopReason { get; set; } = "end_turn";

    // The model of the answer; a fallback answers with another.
    public string Model { get; set; } = "claude-sonnet-5-5";

    // usage.iterations of a call with fallbacks, each attempt's tokens; none when null.
    public JsonArray? Iterations { get; set; }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? "{}" : await request.Content.ReadAsStringAsync(cancellationToken);
        Requests.Add((request, JsonNode.Parse(body)!));

        var message = new JsonObject
        {
            ["id"] = "msg_test",
            ["type"] = "message",
            ["role"] = "assistant",
            ["model"] = Model,
            ["content"] = new JsonArray
            {
                new JsonObject { ["type"] = "thinking", ["thinking"] = string.Empty, ["signature"] = "sig" },
                new JsonObject { ["type"] = "text", ["text"] = Answer },
            },
            ["stop_reason"] = StopReason,
            ["stop_sequence"] = null,
            ["usage"] = new JsonObject
            {
                ["input_tokens"] = 1800,
                ["output_tokens"] = 640,
                ["cache_read_input_tokens"] = 1100,
                ["cache_creation_input_tokens"] = 0,
            },
        };

        if (Iterations is { } iterations)
        {
            message["usage"]!["iterations"] = iterations.DeepClone();
        }

        if (StopReason == "refusal")
        {
            message["stop_details"] = new JsonObject { ["type"] = "refusal", ["category"] = "cyber", ["explanation"] = "declined" };
        }

        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(message.ToJsonString(), Encoding.UTF8, "application/json"),
        };
    }
}
