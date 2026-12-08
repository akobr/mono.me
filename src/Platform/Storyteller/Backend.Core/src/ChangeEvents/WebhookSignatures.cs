using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace _42.Platform.Storyteller.ChangeEvents;

// The headers of Standard Webhooks (https://www.standardwebhooks.com): webhook-id, webhook-timestamp and
// webhook-signature, the base64 of the HMAC-SHA256 of "{id}.{timestamp}.{body}" under the bytes of a whsec_ secret, as
// "v1,{signature}". During the grace of a rotation the previous secret signs too, so a receiver that still holds it
// accepts the delivery; the signatures are separated by a space.
public static class WebhookSignatures
{
    public const string IdHeader = "webhook-id";
    public const string TimestampHeader = "webhook-timestamp";
    public const string SignatureHeader = "webhook-signature";

    public const string Version = "v1";

    // msg_{webhook}_{view}_{first}_{last}: the webhook, the view and the sequences of the page's first and last events,
    // stable across the retries of the page. A webhook id (32 hex digits) has no '_' and the sequences are digits, so the
    // id is unique also for a view created before the name rule, whose name may hold '_' or '.' (WebhookRules).
    public static string CreateMessageId(string webhookId, string view, long first, long last)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(webhookId);
        ArgumentException.ThrowIfNullOrWhiteSpace(view);
        return string.Create(CultureInfo.InvariantCulture, $"msg_{webhookId}_{view}_{first}_{last}");
    }

    // "v1," and the base64 of the HMAC-SHA256 of "{id}.{timestamp}.{body}" under the key.
    public static string Sign(ReadOnlySpan<byte> key, string messageId, long timestamp, ReadOnlySpan<byte> body)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(messageId);

        var prefix = Encoding.UTF8.GetBytes(string.Create(CultureInfo.InvariantCulture, $"{messageId}.{timestamp}."));
        using var hmac = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA256, key);
        hmac.AppendData(prefix);
        hmac.AppendData(body);
        return $"{Version},{Convert.ToBase64String(hmac.GetHashAndReset())}";
    }

    // The value of webhook-signature: one signature per key, in the keys' order (the current secret first).
    public static string CreateHeader(IReadOnlyList<byte[]> keys, string messageId, long timestamp, ReadOnlySpan<byte> body)
    {
        ArgumentNullException.ThrowIfNull(keys);

        if (keys.Count == 0)
        {
            throw new ArgumentException("A delivery needs at least one signing key.", nameof(keys));
        }

        var signatures = new string[keys.Count];

        for (var index = 0; index < keys.Count; index++)
        {
            signatures[index] = Sign(keys[index], messageId, timestamp, body);
        }

        return string.Join(' ', signatures);
    }
}
