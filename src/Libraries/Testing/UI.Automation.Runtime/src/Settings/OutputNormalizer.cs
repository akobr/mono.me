namespace _42.Testing.UI.Automation.Runtime.Settings;

// One pattern of Output:Normalize: a regular expression and what its matches become, e.g. "<date>".
public sealed class OutputNormalizer
{
    public string Pattern { get; set; } = string.Empty;

    public string Replacement { get; set; } = string.Empty;
}
