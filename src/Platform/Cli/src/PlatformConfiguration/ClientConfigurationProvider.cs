using System;
using System.IO.Abstractions;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using _42.Platform.Cli.Configuration;
using _42.Platform.Cli.Services;
using _42.Platform.Cli.Telemetry;
using _42.Platform.Storyteller.Clients;
using _42.Platform.Storyteller.Sdk.Credentials;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace _42.Platform.Cli.PlatformConfiguration;

// Reads sform's own settings from the platform: GET internal/v1/clients/configuration of the API the run uses, with the
// key of the platform's clients and never with the user's session (docs/Platform/Storyteller/own-configuration.md#the-clients).
// The answer is kept per API in client-configuration.cache.json. Only the first run against an API waits for it, for
// ReadTimeout at most; every later run takes the cache at once, and one older than FreshFor is read again in the
// background, for the run after it. A failure keeps what was read before and is remembered for RetryAfterFailure.
// Telemetry turned off by DO_NOT_TRACK or SFORM_TELEMETRY_OPTOUT makes no request. Nothing here fails a run: whatever
// goes wrong is a debug line in the log, and sform uses its own values.
internal sealed class ClientConfigurationProvider : IClientConfigurationProvider
{
    // The name of the client in the IHttpClientFactory.
    public const string HttpClientName = "sform.client-configuration";

    public static readonly TimeSpan FreshFor = TimeSpan.FromHours(1);

    public static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(2);

    public static readonly TimeSpan RetryAfterFailure = TimeSpan.FromMinutes(10);

    // The answer has a few short settings; anything larger is not from the platform.
    private const long MaxResponseBytes = 64 * 1024;

    private static readonly ClientConfiguration None = new();
    private static readonly JsonSerializerOptions CacheJson = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IFileSystem _fileSystem;
    private readonly Func<string> _cachePath;
    private readonly string _baseUrl;
    private readonly Func<string, string?> _getVariable;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger _logger;
    private readonly Lazy<ClientConfiguration> _configuration;

    public ClientConfigurationProvider(
        IHttpClientFactory httpClientFactory,
        IFileSystem fileSystem,
        CliPaths paths,
        IOptions<GeneralOptions> general,
        TimeProvider timeProvider,
        ILogger<ClientConfigurationProvider> logger)
        : this(httpClientFactory, fileSystem, () => paths.ClientConfigurationCacheFile, general.Value.BaseUrl, Environment.GetEnvironmentVariable, timeProvider, logger)
    {
    }

    // cachePath: read only when it is needed, as it may ask for the user's profile.
    internal ClientConfigurationProvider(
        IHttpClientFactory httpClientFactory,
        IFileSystem fileSystem,
        Func<string> cachePath,
        string? baseUrl,
        Func<string, string?> getVariable,
        TimeProvider timeProvider,
        ILogger logger)
    {
        _httpClientFactory = httpClientFactory;
        _fileSystem = fileSystem;
        _cachePath = cachePath;
        _baseUrl = baseUrl?.Trim() ?? string.Empty;
        _getVariable = getVariable;
        _timeProvider = timeProvider;
        _logger = logger;
        _configuration = new Lazy<ClientConfiguration>(Load);
    }

    // The read of a cache that is not fresh, for the next run; nothing waits for it, and the end of the process ends it.
    internal Task BackgroundRead { get; private set; } = Task.CompletedTask;

    public ClientConfiguration Get()
    {
        return _configuration.Value;
    }

    private ClientConfiguration Load()
    {
        try
        {
            // Without OpenSSL there is no telemetry to set up, and the request over https would only fail.
            if (OpenSsl.IsMissing || TelemetrySettings.IsOptedOutBy(_getVariable) || GetRequestUri() is not { } uri)
            {
                return None;
            }

            if (ReadCache().Find(_baseUrl) is not { } entry)
            {
                // The host is built synchronously; on the thread pool, so no context can hold the continuation.
                return Task.Run(() => ReadAsync(uri, null)).GetAwaiter().GetResult();
            }

            if (IsDue(entry))
            {
                BackgroundRead = Task.Run(() => ReadAsync(uri, entry));
            }

            return entry.Settings;
        }
        catch (Exception exception)
        {
            _logger.LogDebug(exception, "The configuration of sform could not be read from the platform; sform uses its own values");
            return None;
        }
    }

    // The same rule as for credentials, though none is sent: over plain http anybody in between could answer.
    private Uri? GetRequestUri()
    {
        return Uri.TryCreate(_baseUrl, UriKind.Absolute, out var uri) && StorytellerUrlRule.IsAllowed(uri) && uri.Query.Length == 0 && uri.Fragment.Length == 0
            ? new Uri($"{uri.AbsoluteUri.TrimEnd('/')}/{ClientsContract.ConfigurationRoute}")
            : null;
    }

    private bool IsDue(ClientConfigurationCacheEntry entry)
    {
        var age = _timeProvider.GetUtcNow() - entry.CheckedAt;

        // A time ahead of the clock (the clock was set back) counts as old.
        return age < TimeSpan.Zero || age >= (entry.IsFailed ? RetryAfterFailure : FreshFor);
    }

    // Asks the API and keeps the outcome. Never throws.
    private async Task<ClientConfiguration> ReadAsync(Uri uri, ClientConfigurationCacheEntry? cached)
    {
        ClientConfigurationCacheEntry entry;

        try
        {
            entry = await RequestAsync(uri, cached);
        }
        catch (Exception exception)
        {
            _logger.LogDebug(exception, "The configuration of sform could not be read from the platform; sform uses what it read before, or its own values");
            entry = (cached ?? new ClientConfigurationCacheEntry { BaseUrl = _baseUrl }) with { IsFailed = true };
        }

        entry = entry with { CheckedAt = _timeProvider.GetUtcNow() };

        try
        {
            // Read again: another run may have written the entry of another API meanwhile.
            CacheFile.Write(_fileSystem, _cachePath(), JsonSerializer.Serialize(ReadCache().With(entry), CacheJson));
        }
        catch (Exception exception)
        {
            _logger.LogDebug(exception, "The configuration of sform could not be kept");
        }

        return entry.Settings;
    }

    private async Task<ClientConfigurationCacheEntry> RequestAsync(Uri uri, ClientConfigurationCacheEntry? cached)
    {
        using var timeout = new CancellationTokenSource(ReadTimeout);
        using var client = _httpClientFactory.CreateClient(HttpClientName);
        client.MaxResponseContentBufferSize = MaxResponseBytes;
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Options.Set(RequestTargetHandler.IsUntracked, true);
        request.Headers.TryAddWithoutValidation(ClientsContract.KeyHeader, ClientsContract.Key);

        if (cached?.ETag is { } entityTag)
        {
            request.Headers.TryAddWithoutValidation("If-None-Match", entityTag);
        }

        using var response = await client.SendAsync(request, timeout.Token);

        if (response.StatusCode == HttpStatusCode.NotModified && cached is not null)
        {
            return cached with { IsFailed = false };
        }

        // An older API without the endpoint, or a newer one that no longer takes this key: it says nothing, which is an
        // answer, and what it said before no longer counts.
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound)
        {
            return new ClientConfigurationCacheEntry { BaseUrl = _baseUrl };
        }

        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadAsStringAsync(timeout.Token);

        return new ClientConfigurationCacheEntry
        {
            BaseUrl = _baseUrl,
            ETag = response.Headers.ETag?.ToString(),
            Settings = JsonSerializer.Deserialize<ClientsConfiguration>(body)?.Sform ?? None,
        };
    }

    // An empty cache for a missing or unreadable file.
    private ClientConfigurationCacheFile ReadCache()
    {
        try
        {
            var path = _cachePath();
            return _fileSystem.File.Exists(path)
                && JsonSerializer.Deserialize<ClientConfigurationCacheFile>(_fileSystem.File.ReadAllText(path), CacheJson) is { Entries: not null } file
                    ? file
                    : new ClientConfigurationCacheFile();
        }
        catch (Exception exception)
        {
            _logger.LogDebug(exception, "The cache of the configuration of sform could not be read");
            return new ClientConfigurationCacheFile();
        }
    }
}
