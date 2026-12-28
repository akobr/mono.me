using System;
using System.Linq;
using System.Runtime.InteropServices;
using _42.Platform.Cli.Authentication;

namespace _42.Platform.Cli.Services;

// On Linux .NET takes its cryptography from the OpenSSL of the system, which slim container images leave out. It looks for
// it at the first use, a request over https or a certificate, and ends the process without it ("No usable version of
// libssl was found"), which nothing can catch. So sform looks first: what needs OpenSSL says so (Require), and what is no
// part of the command, the telemetry and the error reports, stays off (IsMissing).
internal static class OpenSsl
{
    private const string VersionOverrideVariable = "DOTNET_OPENSSL_VERSION_OVERRIDE";

    // The versions .NET 10 tries on Linux (opensslshim.c of dotnet/runtime).
    private static readonly string[] Versions = ["3", "1.1", "1.0.2", "1.0.0", "10", "4"];

    private static readonly Lazy<bool> Missing = new(() =>
        OperatingSystem.IsLinux() && !IsFound(Environment.GetEnvironmentVariable, name => NativeLibrary.TryLoad(name, out _)));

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
                "sform needs OpenSSL for HTTPS and certificates, and this system has none. Install it with the root certificates, on Debian and Ubuntu: apt-get install openssl ca-certificates");
        }
    }

    internal static bool IsFound(Func<string, string?> getVariable, Func<string, bool> tryLoad)
    {
        return Versions
            .Prepend(getVariable(VersionOverrideVariable))
            .Any(version => !string.IsNullOrEmpty(version) && tryLoad($"libssl.so.{version}"));
    }
}
