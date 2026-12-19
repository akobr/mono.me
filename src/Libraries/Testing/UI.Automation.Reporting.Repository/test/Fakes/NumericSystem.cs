using System.Globalization;
using System.Text.RegularExpressions;

namespace _42.Testing.UI.Automation.Reporting.Repository.UnitTests.Fakes;

// Another system whose ids are numbers with an optional prefix of letters, as Testiny's are: "491", "TC-491" and
// "ACC-06" (case 6) are its ids, "SCH-TYP-06" is not.
internal sealed partial class NumericSystem(string system = "Testiny") : ITestManagementProvider
{
    public string System { get; } = system;

    public string? NormalizeCaseId(string id)
    {
        var match = IdPattern().Match(id.Trim());
        return match.Success ? long.Parse(match.Groups["digits"].Value, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture) : null;
    }

    [GeneratedRegex(@"^(?:[A-Za-z]+[-_]?)?(?<digits>[0-9]{1,18})\z", RegexOptions.CultureInvariant)]
    private static partial Regex IdPattern();
}
