namespace _42.Platform.Cli.Configuration;

public class GeneralOptions
{
    public string BaseUrl { get; set; }

    public string UserAgent { get; set; }

    // general.showHelpLinks: false leaves out the links of sform account and account register (the next steps, the admin
    // UI's onboarding and the documentation), which fit the hosted 2S Platform. A missing key shows them.
    public bool ShowHelpLinks { get; set; } = true;
}
