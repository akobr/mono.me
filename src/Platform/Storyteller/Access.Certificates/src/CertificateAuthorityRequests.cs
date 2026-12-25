using System.Security.Cryptography.X509Certificates;
using _42.Platform.Storyteller.Accessing;

namespace _42.Platform.Storyteller;

// The certificate every kind of machine certificate authority signs for itself.
public static class CertificateAuthorityRequests
{
    public static X500DistinguishedName GetSubject(MachineAuthenticationOptions options)
    {
        return new X500DistinguishedName($"CN=2S Platform Machine CA, O={options.TrustDomain}");
    }

    public static CertificateRequest AddAuthorityExtensions(this CertificateRequest request)
    {
        // Basic Constraints: a CA that signs only leaf certificates.
        request.CertificateExtensions.Add(
            new X509BasicConstraintsExtension(
                certificateAuthority: true,
                hasPathLengthConstraint: true,
                pathLengthConstraint: 0,
                critical: true));

        request.CertificateExtensions.Add(
            new X509KeyUsageExtension(
                X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign,
                critical: true));

        request.CertificateExtensions.Add(
            new X509SubjectKeyIdentifierExtension(request.PublicKey, critical: false));

        return request;
    }
}
