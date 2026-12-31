using System.Buffers.Text;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Azure.Core;
using Azure.Core.Pipeline;
using Azure.Security.KeyVault.Keys;

namespace _42.Platform.Storyteller.KeyValues.Azure.KeyVault.UnitTests;

/// <summary>
/// A Key Vault Premium vault in memory, behind the real <see cref="KeyClient"/>. Unlike Lowkey Vault it keeps the type of
/// every key version (<c>RSA</c> or <c>RSA-HSM</c>), which is what the levels of one vault must not mix up. It creates,
/// reads, rotates and deletes keys and opens wrapped data keys with real RSA; names are compared without case, as in
/// Key Vault. A key type here says nothing about hardware: that is proven in Azure only.
/// </summary>
internal sealed class FakeKeyVault(string host = "fake-premium.vault.azure.net") : HttpMessageHandler
{
    public const string Software = "RSA";
    public const string Hardware = "RSA-HSM";

    private readonly Lock _lock = new();
    private readonly Dictionary<string, List<KeyVersion>> _keys = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _deleted = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _requests = [];

    public Uri Uri { get; } = new($"https://{host}/");

    /// <summary>Gets the keys that are not deleted, with the type of their current version.</summary>
    public IReadOnlyDictionary<string, string> KeyTypes
    {
        get
        {
            lock (_lock)
            {
                return _keys.ToDictionary(entry => entry.Key, entry => entry.Value[^1].Type, StringComparer.OrdinalIgnoreCase);
            }
        }
    }

    public IReadOnlyCollection<string> DeletedKeys
    {
        get
        {
            lock (_lock)
            {
                return _deleted.ToList();
            }
        }
    }

    /// <summary>Gets the requests as "GET /keys/{name}/{version}", without the challenges of the authentication.</summary>
    public IReadOnlyList<string> Requests
    {
        get
        {
            lock (_lock)
            {
                return _requests.ToList();
            }
        }
    }

    public KeyClient CreateClient()
    {
        return new KeyClient(Uri, new FakeCredential(), new KeyClientOptions
        {
            Transport = new HttpClientTransport(new HttpClient(this, disposeHandler: false)),
            Retry = { MaxRetries = 0 },
        });
    }

    /// <summary>Adds a key, or a version of one, as an operator does by hand; returns the version.</summary>
    public string Add(string name, string type)
    {
        lock (_lock)
        {
            return AddVersion(name, type).Id;
        }
    }

    public string CurrentVersion(string name)
    {
        lock (_lock)
        {
            return _keys[name][^1].Id;
        }
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.Headers.Authorization is null)
        {
            var challenge = new HttpResponseMessage(HttpStatusCode.Unauthorized) { RequestMessage = request };
            challenge.Headers.TryAddWithoutValidation(
                "WWW-Authenticate",
                "Bearer authorization=\"https://login.microsoftonline.com/00000000-0000-0000-0000-000000000001\", resource=\"https://vault.azure.net\"");
            return challenge;
        }

        var body = request.Content is null ? null : JsonNode.Parse(await request.Content.ReadAsStringAsync(cancellationToken));
        var path = request.RequestUri!.AbsolutePath;

        lock (_lock)
        {
            _requests.Add($"{request.Method} {path}");
            var (status, answer) = Answer(request.Method, path.Trim('/').Split('/'), body);
            return new HttpResponseMessage(status)
            {
                RequestMessage = request,
                Content = new StringContent(answer.ToJsonString(), Encoding.UTF8, "application/json"),
            };
        }
    }

    private static (HttpStatusCode Status, JsonNode Answer) Error(HttpStatusCode status, string code)
    {
        return (status, new JsonObject { ["error"] = new JsonObject { ["code"] = code, ["message"] = code } });
    }

    // keys/{name}[/{version or action}[/{action}]]
    private (HttpStatusCode Status, JsonNode Answer) Answer(HttpMethod method, string[] path, JsonNode? body)
    {
        var name = path[1];
        var last = path.Length > 2 ? path[^1] : null;

        if (method == HttpMethod.Post && last == "create")
        {
            return _deleted.Contains(name)
                ? Error(HttpStatusCode.Conflict, "ObjectIsDeletedButRecoverable")
                : (HttpStatusCode.OK, ToBundle(name, AddVersion(name, body!["kty"]!.GetValue<string>())));
        }

        if (!_keys.TryGetValue(name, out var versions))
        {
            return Error(HttpStatusCode.NotFound, "KeyNotFound");
        }

        if (method == HttpMethod.Post && last == "rotate")
        {
            return (HttpStatusCode.OK, ToBundle(name, AddVersion(name, versions[^1].Type)));
        }

        if (method == HttpMethod.Put && last == "rotationpolicy")
        {
            return (HttpStatusCode.OK, body!.DeepClone());
        }

        if (method == HttpMethod.Delete)
        {
            _keys.Remove(name);
            _deleted.Add(name);
            var deleted = ToBundle(name, versions[^1]);
            deleted["recoveryId"] = new Uri(Uri, $"deletedkeys/{name}").ToString();
            return (HttpStatusCode.OK, deleted);
        }

        var version = path.Length > 2 && last is not ("wrapkey" or "unwrapkey") || path.Length > 3
            ? versions.SingleOrDefault(candidate => candidate.Id == path[2])
            : versions[^1];

        if (version is null)
        {
            return Error(HttpStatusCode.NotFound, "KeyNotFound");
        }

        if (method == HttpMethod.Get)
        {
            return (HttpStatusCode.OK, ToBundle(name, version));
        }

        var value = Base64Url.DecodeFromChars(body!["value"]!.GetValue<string>());
        var result = last == "wrapkey"
            ? version.Key.Encrypt(value, RSAEncryptionPadding.OaepSHA256)
            : version.Key.Decrypt(value, RSAEncryptionPadding.OaepSHA256);
        return (HttpStatusCode.OK, new JsonObject { ["kid"] = GetId(name, version), ["value"] = Base64Url.EncodeToString(result) });
    }

    private KeyVersion AddVersion(string name, string type)
    {
        if (!_keys.TryGetValue(name, out var versions))
        {
            _keys[name] = versions = [];
        }

        var version = new KeyVersion(Guid.NewGuid().ToString("N"), type, RSA.Create(2048), DateTimeOffset.UtcNow);
        versions.Add(version);
        return version;
    }

    private string GetId(string name, KeyVersion version) => new Uri(Uri, $"keys/{name}/{version.Id}").ToString();

    private JsonObject ToBundle(string name, KeyVersion version)
    {
        var key = version.Key.ExportParameters(includePrivateParameters: false);
        var attributes = new JsonObject { ["enabled"] = true, ["created"] = version.Created.ToUnixTimeSeconds(), ["updated"] = version.Created.ToUnixTimeSeconds() };

        if (version.Type == Hardware)
        {
            attributes["hsmPlatform"] = "2";
        }

        return new JsonObject
        {
            ["key"] = new JsonObject
            {
                ["kid"] = GetId(name, version),
                ["kty"] = version.Type,
                ["key_ops"] = JsonSerializer.SerializeToNode(new[] { "wrapKey", "unwrapKey" }),
                ["n"] = Base64Url.EncodeToString(key.Modulus),
                ["e"] = Base64Url.EncodeToString(key.Exponent),
            },
            ["attributes"] = attributes,
        };
    }

    private sealed record KeyVersion(string Id, string Type, RSA Key, DateTimeOffset Created);

    private sealed class FakeCredential : TokenCredential
    {
        public override AccessToken GetToken(TokenRequestContext requestContext, CancellationToken cancellationToken) => new("fake", DateTimeOffset.UtcNow.AddHours(1));

        public override ValueTask<AccessToken> GetTokenAsync(TokenRequestContext requestContext, CancellationToken cancellationToken) => new(GetToken(requestContext, cancellationToken));
    }
}
