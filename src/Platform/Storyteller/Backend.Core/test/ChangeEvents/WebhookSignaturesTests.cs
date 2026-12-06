using System.Text;
using _42.Platform.Storyteller.ChangeEvents;

namespace _42.Platform.Storyteller.Backend.Core.UnitTests.ChangeEvents;

// The signatures of Standard Webhooks: the example of its reference libraries, one signature per key during the grace of a
// rotation, and the id of a page.
public class WebhookSignaturesTests
{
    // The vector of the Standard Webhooks libraries (libraries/csharp/StandardWebhooks.Tests/WebhookTest.cs,
    // verifyWebhookSignWorks): its secret is whsec_MfKQ9r8GKYqrTwjUPD8ILPZIo2LaLaSw.
    [Fact]
    public void Sign_MatchesTheExampleOfStandardWebhooks()
    {
        var key = Convert.FromBase64String("MfKQ9r8GKYqrTwjUPD8ILPZIo2LaLaSw");
        var body = Encoding.UTF8.GetBytes("{\"test\": 2432232314}");

        WebhookSignatures.Sign(key, "msg_p5jXN8AQM9LWM0D4loKWxJek", 1614265330, body)
            .ShouldBe("v1,g0hM9SsE+OTPJTGt/tmIKtSyZlE3uFJELVlNIOLJ1OE=");
    }

    [Fact]
    public void CreateHeader_SignsWithEveryKey_CurrentFirst_SeparatedByASpace()
    {
        var current = Enumerable.Range(1, 32).Select(value => (byte)value).ToArray();
        var previous = Enumerable.Range(101, 32).Select(value => (byte)value).ToArray();
        var body = Encoding.UTF8.GetBytes("[]");

        var header = WebhookSignatures.CreateHeader([current, previous], "msg_a_default_1_2", 1765015200, body);

        header.ShouldBe(
            $"{WebhookSignatures.Sign(current, "msg_a_default_1_2", 1765015200, body)} {WebhookSignatures.Sign(previous, "msg_a_default_1_2", 1765015200, body)}");
        header.Split(' ').ShouldAllBe(signature => signature.StartsWith("v1,", StringComparison.Ordinal));
        Should.Throw<ArgumentException>(() => WebhookSignatures.CreateHeader([], "msg_a_default_1_2", 1765015200, body));
    }

    [Fact]
    public void Sign_CoversTheIdTheTimestampAndEveryByteOfTheBody()
    {
        var key = new byte[32];
        var body = Encoding.UTF8.GetBytes("[{\"id\":\"1\"}]");
        var signature = WebhookSignatures.Sign(key, "msg_a_default_1_1", 100, body);

        WebhookSignatures.Sign(key, "msg_a_default_1_2", 100, body).ShouldNotBe(signature);
        WebhookSignatures.Sign(key, "msg_a_default_1_1", 101, body).ShouldNotBe(signature);
        WebhookSignatures.Sign(key, "msg_a_default_1_1", 100, Encoding.UTF8.GetBytes("[{\"id\":\"1\"} ]")).ShouldNotBe(signature);
    }

    [Fact]
    public void CreateMessageId_NamesTheWebhookTheViewAndThePage_WithoutDots()
    {
        WebhookSignatures.CreateMessageId("0193a1b2c3d47e8f9a0b1c2d3e4f5a6b", "staging-eu", 101, 200)
            .ShouldBe("msg_0193a1b2c3d47e8f9a0b1c2d3e4f5a6b_staging-eu_101_200");
    }
}
