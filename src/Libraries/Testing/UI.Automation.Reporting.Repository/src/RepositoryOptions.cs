using System.Text.RegularExpressions;

namespace _42.Testing.UI.Automation.Reporting.Repository;

// The Reporting:Repository section. The runtime reads the cases (and publishes recordings) of a system whose section
// exists, so a suite in repository mode sets at least one key, e.g. CasesPath. No key is a secret.
public sealed partial class RepositoryOptions
{
    // The section of the options: Reporting:<System>, as the runtime binds a provider's settings.
    public const string SectionName = "Reporting:" + RepositoryProvider.SystemName;

    public const string DefaultCasesPath = "cases";

    // The folder of the run summaries in the recording store, below Recording:Store:Prefix.
    public const string RunsFolder = "runs";

    private static readonly string[] CaseUrlPlaceholders = ["CaseId", "Path"];

    // The folder of the case files, relative to the directory of the test assembly (the suite copies them there as
    // cases/), or absolute.
    public string CasesPath { get; set; } = DefaultCasesPath;

    // The browser link of a case, in the timeline of its recordings and the run summary, with {CaseId} and {Path} (the
    // file's path below the cases folder, e.g. Schemas/SchemaRestoreTests/SCH-TYP-06.md), e.g.
    // https://github.com/akobr/mono.me/blob/main/docs/Platform/Cli.AutomationTests/cases/{Path}; empty for none.
    public string? CaseUrlTemplate { get; set; }

    // Writes each run reported to the repository (Reporting:Enabled with this system) into the recording store:
    // runs/<yyyyMMdd-HHmmss>-<commit7>/results.jsonl and summary.md. Off by default: the reporter then writes nothing.
    public bool Runs { get; set; }

    // Null without a template, and for a link that is not an absolute URL.
    public Uri? FormatCaseUrl(RepositoryCase testCase)
    {
        ArgumentNullException.ThrowIfNull(testCase);

        if (string.IsNullOrWhiteSpace(CaseUrlTemplate))
        {
            return null;
        }

        var url = PlaceholderPattern().Replace(CaseUrlTemplate.Trim(), match => match.Groups["name"].Value.ToLowerInvariant() switch
        {
            "caseid" => Uri.EscapeDataString(testCase.Id),
            "path" => string.Join('/', testCase.Path.Split('/').Select(Uri.EscapeDataString)),
            _ => match.Value,
        });

        return Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri : null;
    }

    // The messages start with the key below section (the runtime puts "Reporting:Repository: " in front).
    public IReadOnlyList<string> Validate(string section = SectionName)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(CasesPath))
        {
            errors.Add($"CasesPath must not be empty; it is the folder of the case files ({section}:CasesPath, '{DefaultCasesPath}' by default), relative to the directory of the test assembly.");
        }

        if (!string.IsNullOrWhiteSpace(CaseUrlTemplate))
        {
            foreach (Match match in PlaceholderPattern().Matches(CaseUrlTemplate))
            {
                var name = match.Groups["name"].Value;
                if (!CaseUrlPlaceholders.Contains(name, StringComparer.OrdinalIgnoreCase))
                {
                    errors.Add($"CaseUrlTemplate has the unknown placeholder {{{name}}}; use {string.Join(", ", CaseUrlPlaceholders.Select(placeholder => $"{{{placeholder}}}"))}.");
                }
            }
        }

        return errors;
    }

    // Anything in braces, so that a mistyped placeholder ({Path2}, {Case-Id}) is an unknown one and not a part of the URL.
    [GeneratedRegex(@"\{(?<name>[^{}]*)\}", RegexOptions.CultureInvariant)]
    private static partial Regex PlaceholderPattern();
}
