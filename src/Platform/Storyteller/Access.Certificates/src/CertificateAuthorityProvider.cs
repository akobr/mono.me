using System.Security.Cryptography.X509Certificates;
using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Accessing.Model;
using _42.Utils.Async;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace _42.Platform.Storyteller;

// What every certificate authority provider shares: the cached reads, which never create anything, and the creation,
// which only GetActiveAsync does. A provider of one kind loads the stored authority and creates a new one.
public abstract class CertificateAuthorityProvider : ICertificateAuthorityProvider
{
    // How long this instance believes that there is no authority. Another instance may create it at any time, and until
    // this one reads it, it refuses the certificates that authority signs.
    public static readonly TimeSpan MissingAuthorityLifetime = TimeSpan.FromSeconds(30);

    private readonly IOptions<MachineAuthenticationOptions> _options;
    private readonly ILogger _logger;
    private readonly CachedAsync<Lookup> _active;
    private readonly CachedAsync<IReadOnlyList<X509Certificate2>> _trusted;
    private readonly SemaphoreSlim _creationGate = new(1, 1);

    protected CertificateAuthorityProvider(
        CertificateAuthorityKind kind,
        ICertificateAuthorityStore store,
        IOptions<MachineAuthenticationOptions> options,
        ILogger logger,
        TimeProvider? timeProvider = null)
    {
        _options = options;
        _logger = logger;

        var clock = timeProvider ?? TimeProvider.System;
        var refreshInterval = options.Value.Authority.RefreshInterval;
        var missingLifetime = refreshInterval < MissingAuthorityLifetime ? refreshInterval : MissingAuthorityLifetime;

        _active = new CachedAsync<Lookup>(
            async () => new Lookup(await LoadAsync()),
            lookup => lookup.Material is null ? missingLifetime : refreshInterval,
            exception => logger.LogError(exception, "The certificate authority could not be read again; the last answer stays in use"),
            () => clock.GetUtcNow().UtcDateTime);
        _trusted = new CachedAsync<IReadOnlyList<X509Certificate2>>(
            () => store.GetAllCertificatesAsync(kind),
            certificates => certificates.Count < 1 ? missingLifetime : refreshInterval,
            exception => logger.LogError(exception, "The trusted certificate authorities could not be read again; the last answer stays in use"),
            () => clock.GetUtcNow().UtcDateTime);
    }

    protected MachineAuthenticationOptions Options => _options.Value;

    public async Task<CertificateAuthorityMaterial> GetActiveAsync()
    {
        return await FindActiveAsync() ?? await FindOrCreateAsync();
    }

    public async Task<CertificateAuthorityMaterial?> FindActiveAsync()
    {
        var lookup = await _active.GetValueAsync();
        return lookup.Material;
    }

    public Task<IReadOnlyList<X509Certificate2>> GetTrustedAsync()
    {
        return _trusted.GetValueAsync();
    }

    // The stored authority of the kind, or null.
    protected abstract Task<CertificateAuthorityMaterial?> LoadAsync();

    // Creates and stores an authority, and returns the one that is stored then: another instance may have been faster.
    protected abstract Task<CertificateAuthorityMaterial> CreateAsync();

    private async Task<CertificateAuthorityMaterial> FindOrCreateAsync()
    {
        await _creationGate.WaitAsync();

        try
        {
            // Past the cache, whose answer can be old, or the last one before the store failed. When this read fails,
            // nothing is created.
            if (await LoadAsync() is { } existing)
            {
                return existing;
            }

            if (!Options.Authority.IsAutoBootstrapEnabled)
            {
                throw new InvalidOperationException(
                    "There is no machine certificate authority, and MachineAuth:Authority:IsAutoBootstrapEnabled doesn't allow the API to create one.");
            }

            _logger.LogInformation("There is no machine certificate authority yet; creating it to issue the first certificate");
            return await CreateAsync();
        }
        finally
        {
            // Also after a failure, which can come after the authority was stored.
            _active.Invalidate();
            _trusted.Invalidate();
            _creationGate.Release();
        }
    }

    private sealed record Lookup(CertificateAuthorityMaterial? Material);
}
