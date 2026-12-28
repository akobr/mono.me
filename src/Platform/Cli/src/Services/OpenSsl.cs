using System;
using System.Security.Cryptography;
using _42.Platform.Cli.Authentication;

namespace _42.Platform.Cli.Services;

// On Linux .NET takes its cryptography from the OpenSSL of the system, which slim container images leave out. It looks for
// it at the first use, a request over https, a certificate or an encryption, and ends the process without it ("No usable
// version of libssl was found"), which nothing can catch. So sform asks first: what needs OpenSSL says so (Require), and
// what is no part of the command, the telemetry and the error reports, stays off (IsMissing).
internal static class OpenSsl
{
    private static readonly Lazy<bool> Missing = new(() => OperatingSystem.IsLinux() && !IsFound(() => RSA.Create().Dispose()));

    // Always false on Windows and macOS, whose cryptography is their own.
    public static bool IsMissing => Missing.Value;

    public static void Require()
    {
        Require(IsMissing);
    }

    internal static void Require(bool isMissing)
    {
        if (isMissing)
        {
            throw new AuthenticationException(
                AuthenticationFailureReason.Configuration,
                "sform needs OpenSSL for HTTPS, certificates and encryption, and this system has none. Install it with the root certificates, on Debian and Ubuntu: apt-get install openssl ca-certificates");
        }
    }

    // RSA without a key is the use of OpenSSL that .NET answers with an exception when there is none, instead of ending the
    // process. sform does not look for the library itself, as only .NET knows where: the one of a distribution may have
    // the path compiled in (Nix), or be linked to the library, and then its own native library does not load.
    internal static bool IsFound(Action createKey)
    {
        try
        {
            createKey();
            return true;
        }
        catch (Exception exception) when (exception is PlatformNotSupportedException or DllNotFoundException or TypeInitializationException)
        {
            return false;
        }
    }
}
