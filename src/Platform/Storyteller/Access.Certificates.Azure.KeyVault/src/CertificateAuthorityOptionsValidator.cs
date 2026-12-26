using _42.Platform.Storyteller.Accessing;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace _42.Platform.Storyteller;

// Stops the start of a deployment that would issue certificates from an authority whose private key isn't protected (in
// the database, or in the emulator of a vault), or certificates that no machine could sign in with. Development keeps
// both, and so does a deployment that turns the certificate kinds off.
public sealed class CertificateAuthorityOptionsValidator(IHostEnvironment environment, bool usesEmulator)
    : IValidateOptions<MachineAuthenticationOptions>
{
    private const string TurnOffHint =
        "or turn off the kinds Certificate and CertificateAndApiKey with MachineAuth:DisabledCredentialKinds.";

    public ValidateOptionsResult Validate(string? name, MachineAuthenticationOptions options)
    {
        if (environment.IsDevelopment() || !options.AllowsCertificates())
        {
            return ValidateOptionsResult.Success;
        }

        var failures = new List<string>();

        if (options.Authority.Kind != CertificateAuthorityKind.KeyVault)
        {
            failures.Add(
                $"MachineAuth:Authority:Kind {options.Authority.Kind} keeps the private key of the certificate authority readable in the database. " +
                $"Set it to KeyVault, {TurnOffHint}");
        }
        else if (usesEmulator)
        {
            // Production refuses the emulator for every key; the key/value pairs of another environment may use it.
            failures.Add(
                "KeyValues:Protection:Emulator is true, so the private key of the certificate authority would be in an emulator, which lets anybody use it. " +
                $"Set it to false, {TurnOffHint}");
        }

        if (!options.IsCertificateHeaderFromClientAllowed)
        {
            failures.Add(
                "MachineAuth:IsCertificateHeaderFromClientAllowed is false, so no machine could sign in with its certificate. " +
                $"Set it to true behind a front end that fills the header itself, {TurnOffHint}");
        }

        return failures.Count > 0
            ? ValidateOptionsResult.Fail(failures)
            : ValidateOptionsResult.Success;
    }
}
