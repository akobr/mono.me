using System;
using System.Collections.Generic;
using System.IO.Abstractions;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using _42.Platform.Cli.Services;
using _42.Utils.Async;

namespace _42.Platform.Cli.Authentication;

// The registered IAuthenticationService. Machine credentials in STORYTELLER_* variables win; the
// stored user session is then never touched. Otherwise the provider is known only after discovery,
// so the Entra ID or AuthKit implementation is created on first use; commands that never sign in
// never call the server.
public sealed class AuthenticationServiceSelector : IAuthenticationService, IDisposable
{
    private readonly IAuthenticationConfigurationResolver _resolver;
    private readonly MachineAuthenticationService _machine;
    private readonly AsyncLazy<IAuthenticationService> _inner;

    public AuthenticationServiceSelector(
        IAuthenticationConfigurationResolver resolver,
        IFileSystem fileSystem,
        IHttpClientFactory httpClientFactory,
        ITokenStore tokenStore,
        MachineAuthenticationService machine,
        TokenStorage tokenStorage)
    {
        _resolver = resolver;
        _machine = machine;
        _inner = new AsyncLazy<IAuthenticationService>(async () =>
        {
            // Every sign-in of a user goes over https, and the names of the stored ones are hashed.
            OpenSsl.Require();
            var settings = await resolver.ResolveAsync();
            return settings.Provider switch
            {
                AuthenticationProvider.AuthKit => new AuthKitAuthenticationService(
                    httpClientFactory.CreateClient(nameof(AuthKitAuthenticationService)),
                    tokenStore,
                    settings),
                _ => new EntraIdAuthenticationService(fileSystem, settings, tokenStorage),
            };
        });
    }

    public async Task<SignedInUser?> GetSignedInUserAsync(CancellationToken cancellationToken = default)
    {
        return _machine.IsConfigured
            ? await _machine.GetSignedInUserAsync(cancellationToken)
            : await (await _inner).GetSignedInUserAsync(cancellationToken);
    }

    public async Task<string?> GetAccessTokenAsync(CancellationToken cancellationToken = default)
    {
        return _machine.IsConfigured
            ? await _machine.GetAccessTokenAsync(cancellationToken)
            : await (await _inner).GetAccessTokenAsync(cancellationToken);
    }

    public async Task<SignedInUser> LoginWithDeviceCodeAsync(
        Func<DeviceCodePrompt, Task> onPrompt,
        Func<IReadOnlyList<OrganizationChoice>, Task<string>>? selectOrganization = null,
        string? organizationId = null,
        CancellationToken cancellationToken = default)
    {
        return _machine.IsConfigured
            ? await _machine.LoginWithDeviceCodeAsync(onPrompt, selectOrganization, organizationId, cancellationToken)
            : await (await _inner).LoginWithDeviceCodeAsync(onPrompt, selectOrganization, organizationId, cancellationToken);
    }

    // Also forgets the discovered provider, so the next sign-in follows a server that switched.
    // A machine has nothing stored, and the user session stays as it is.
    public async Task LogoutAsync(CancellationToken cancellationToken = default)
    {
        if (_machine.IsConfigured)
        {
            await _machine.LogoutAsync(cancellationToken);
            return;
        }

        await (await _inner).LogoutAsync(cancellationToken);
        await _resolver.ForgetAsync(cancellationToken);
    }

    public void Dispose()
    {
        if (_inner.IsValueCreated && _inner.Value.IsCompletedSuccessfully && _inner.Value.Result is IDisposable disposable)
        {
            disposable.Dispose();
        }
    }
}
