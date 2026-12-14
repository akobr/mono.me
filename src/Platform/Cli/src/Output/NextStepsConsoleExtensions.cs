using _42.CLI.Toolkit.Output;
using _42.Platform.Cli.Configuration;

namespace _42.Platform.Cli.Output;

// Where to go after sform account: the admin UI, the exhibition and the documentation of the hosted platform, or the
// documentation alone for any other API (HostedPlatform). No line names account register, which the automation tests' target
// check reads as an account that does not exist.
internal static class NextStepsConsoleExtensions
{
    // After a new sign-in to an account, and after sform account register created one.
    public static void WriteNextSteps(this IExtendedConsole @this, bool hostedApi)
    {
        @this.WriteLine();

        if (!hostedApi)
        {
            @this.WriteDocumentation();
            return;
        }

        @this.WriteLine("Next steps on the hosted 2S Platform:");
        @this.WriteLine("  Admin UI:       ", HostedPlatform.AdminUi.OriginalString.ThemedHighlight(@this.Theme));
        @this.WriteLine(
            "  Exhibition:     ",
            HostedPlatform.Exhibition.OriginalString.ThemedHighlight(@this.Theme),
            " (the live demo, read-only)".ThemedLowlight(@this.Theme));
        @this.WriteLine("  Documentation:  ", HostedPlatform.Documentation.OriginalString.ThemedHighlight(@this.Theme));
    }

    // After the sentence that the account is not registered: on the hosted platform, the admin UI creates it too, and a phone
    // opens it from the QR code, which ends the output, as its size check counts only the line after it.
    public static void WriteOnboarding(this IExtendedConsole @this, bool hostedApi, IQrCodeWriter qrCode)
    {
        if (!hostedApi)
        {
            @this.WriteDocumentation();
            return;
        }

        @this.WriteLine(
            "Or create it in the admin UI at ",
            HostedPlatform.AdminUi.OriginalString.ThemedHighlight(@this.Theme),
            "; its onboarding also offers the exhibition.");
        @this.WriteLine(
            "Then choose your default project with ",
            "sform account set".ThemedHighlight(@this.Theme),
            ".");
        @this.WriteDocumentation();
        qrCode.TryWrite(HostedPlatform.AdminUi, "To open the admin UI on your phone, scan this QR code:");
    }

    private static void WriteDocumentation(this IExtendedConsole @this)
    {
        @this.WriteLine(
            "The documentation is at ",
            HostedPlatform.Documentation.OriginalString.ThemedHighlight(@this.Theme),
            ".");
    }
}
