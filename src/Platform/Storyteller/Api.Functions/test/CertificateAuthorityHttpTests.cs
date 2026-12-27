using System.Reflection;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using _42.Platform.Storyteller.Accessing;
using _42.Platform.Storyteller.Accessing.Model;
using _42.Platform.Storyteller.Api.ErrorHandling;
using _42.Platform.Storyteller.Api.Models;
using _42.Platform.Storyteller.Api.V1;
using _42.Platform.Storyteller.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace _42.Platform.Storyteller.Api.Functions.UnitTests;

// GET v1/access/certificate-authority is anonymous, so it only reads: it must never make the API create the authority.
public class CertificateAuthorityHttpTests
{
    private readonly ReadOnlyProvider _provider = new();

    [Fact]
    public async Task TheAuthority_IsAnsweredAsPem()
    {
        using var certificate = CreateCertificate();
        _provider.Certificate = certificate;

        var result = await GetAsync(new MachineAuthenticationOptions());

        var content = result.ShouldBeOfType<ContentResult>();
        content.StatusCode.ShouldBe(200);
        content.ContentType.ShouldBe("application/x-pem-file");
        content.Content.ShouldBe(certificate.ExportCertificatePem());
    }

    [Fact]
    public async Task WithoutAnAuthority_ItIsNotFound_AndNothingIsCreated()
    {
        var result = await GetAsync(new MachineAuthenticationOptions());

        ShouldBeNotFound(result).ShouldContain("first certificate");
        _provider.Reads.ShouldBe(1);
    }

    // Whatever the store holds, e.g. an authority from before the kinds were turned off: it isn't even read.
    [Fact]
    public async Task WithTheCertificateKindsTurnedOff_ItIsNotFound_WithoutARead()
    {
        using var certificate = CreateCertificate();
        _provider.Certificate = certificate;
        var options = new MachineAuthenticationOptions
        {
            DisabledCredentialKinds = [MachineCredentialKind.Certificate, MachineCredentialKind.CertificateAndApiKey],
        };

        var result = await GetAsync(options);

        ShouldBeNotFound(result).ShouldContain("doesn't use client certificates");
        _provider.Reads.ShouldBe(0);
    }

    [Fact]
    public async Task WithoutAProvider_ItIsNotFound()
    {
        ShouldBeNotFound(await GetAsync(new MachineAuthenticationOptions(), withProvider: false));
    }

    private static string ShouldBeNotFound(IActionResult result)
    {
        var error = result.ShouldBeOfType<NotFoundObjectResult>().Value.ShouldBeOfType<ErrorResponse>();
        error.ErrorCode.ShouldBe(ErrorCodes.NotFound);
        return error.Message;
    }

    private static X509Certificate2 CreateCertificate()
    {
        using var key = RSA.Create(2048);
        return new CertificateRequest("CN=2S Platform Machine CA", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
            .CreateSelfSigned(DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddYears(1));
    }

    private Task<IActionResult> GetAsync(MachineAuthenticationOptions options, bool withProvider = true)
    {
        var http = new AccessHttp(
            DispatchProxy.Create<IAccessService, ConfigurationPatchHttpTests.UntouchedProxy>(),
            FunctionTestDoubles.ApiJsonOptions,
            NullLogger<AccessHttp>.Instance,
            withProvider ? _provider : null,
            availability: new AppSettingsAvailability(options));
        var (_, request) = FunctionTestDoubles.CreateRequest(new ServiceCollection().BuildServiceProvider());

        return http.GetCertificateAuthority(request);
    }

    // Everything but the read of the authority fails: GetActiveAsync would create one.
    private sealed class ReadOnlyProvider : ICertificateAuthorityProvider
    {
        public X509Certificate2? Certificate { get; set; }

        public int Reads { get; private set; }

        public Task<CertificateAuthorityMaterial?> FindActiveAsync()
        {
            Reads++;
            return Task.FromResult(Certificate is null ? null : new CertificateAuthorityMaterial(Certificate, null!));
        }

        public Task<CertificateAuthorityMaterial> GetActiveAsync()
        {
            throw new InvalidOperationException("The endpoint must not create an authority.");
        }

        public Task<IReadOnlyList<X509Certificate2>> GetTrustedAsync()
        {
            throw new InvalidOperationException("The endpoint reads the active authority only.");
        }
    }
}
