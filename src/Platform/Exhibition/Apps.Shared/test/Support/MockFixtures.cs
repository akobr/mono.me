using System;
using System.IO;
using System.IO.Abstractions;
using System.Threading.Tasks;
using _42.Platform.Exhibition.Apps.Shared.UnitTests.Stage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace _42.Platform.Exhibition.Apps.Shared.UnitTests.Support;

// The fixtures of the SPA's mock that the applications produce: {app}.tenants.json is the application's real answer of
// GET /api/tenants at the baseline, and {app}.app.json its real answer of GET /api/app, so the mock cannot part from
// the application unnoticed. A test compares the committed file with the answer of now; with
// EXHIBITION_WRITE_FIXTURES=1 it writes the file instead (FixtureFiles).
//
// The test project links both committed files into its output, each as:
//   <None Include="..\..\ui\src\app\mock\fixtures\{app}.tenants.json" Link="Fixtures\mock\{app}.tenants.json"
//         CopyToOutputDirectory="PreserveNewest" Condition="Exists('..\..\ui\src\app\mock\fixtures\{app}.tenants.json')" />
internal static class MockFixtures
{
    private const string OutputFolder = "Fixtures/mock";
    private const string SourceFolder = "src/Platform/Exhibition/ui/src/app/mock/fixtures";

    // The answer of GET /api/tenants of a host that was just started with its defaults: the stage at its baseline, the
    // clock at ExhibitStage.BaselineNow, no session and no Director. So every time and every tag in it is the same in
    // every run. Null when the committed file holds it, otherwise what is wrong.
    public static Task<string?> VerifyTenantsAsync(ExhibitionAppHost host, string app)
    {
        return VerifyAsync(host, app, "/api/tenants", "tenants");
    }

    // The answer of GET /api/app of such a host: the Solution as the data set describes it, the stage, the two speeds
    // with no run on stage, the choices of an application that publishes some, and the time of the baseline.
    public static Task<string?> VerifyAppAsync(ExhibitionAppHost host, string app)
    {
        return VerifyAsync(host, app, "/api/app", "app");
    }

    // name: the part of the file's name after the application's, as tenants in crm.tenants.json.
    private static async Task<string?> VerifyAsync(ExhibitionAppHost host, string app, string route, string name)
    {
        ArgumentNullException.ThrowIfNull(host);

        var answer = await host.GetAsync(route);

        if ((int)answer.Status != 200)
        {
            return $"GET {route} of '{app}' answered {(int)answer.Status}, so there is no fixture to compare: {answer.Text}";
        }

        var fileSystem = new FileSystem();
        var outputPath = $"{OutputFolder}/{app}.{name}.json";
        var sourcePath = $"{SourceFolder}/{app}.{name}.json";
        var expected = FixtureFiles.Format(Parse(answer.Text));
        var path = fileSystem.Path.Combine([AppContext.BaseDirectory, .. outputPath.Split('/')]);

        // Writing, and a file that is not there yet, are the business of the fixture files.
        if (FixtureFiles.IsWriting || !fileSystem.File.Exists(path))
        {
            return FixtureFiles.Verify(fileSystem, outputPath, sourcePath, expected);
        }

        // The file lives in the SPA's package, where a formatter may lay it out its own way. So the documents are
        // compared, each in the layout of a fixture, and not the texts.
        string committed;

        try
        {
            committed = FixtureFiles.Format(Parse(fileSystem.File.ReadAllText(path)));
        }
        catch (JsonException)
        {
            return $"The fixture '{sourcePath}' is no JSON. Run the tests with {FixtureFiles.WriteVariable}=1, build again and commit the file.";
        }

        return string.Equals(committed, expected, StringComparison.Ordinal)
            ? null
            : $"The fixture '{sourcePath}' is not the answer of '{app}' now: {DescribeFirstDifference(committed, expected)} "
              + $"If the change is meant, run the tests with {FixtureFiles.WriteVariable}=1, build again and commit the file.";
    }

    // The first line that differs, with both documents in the layout of a fixture.
    private static string DescribeFirstDifference(string committed, string expected)
    {
        var committedLines = committed.Split('\n');
        var expectedLines = expected.Split('\n');

        for (var index = 0; index < Math.Max(committedLines.Length, expectedLines.Length); index++)
        {
            var was = index < committedLines.Length ? committedLines[index].Trim() : "(the end of the file)";
            var now = index < expectedLines.Length ? expectedLines[index].Trim() : "(the end of the answer)";

            if (!string.Equals(was, now, StringComparison.Ordinal))
            {
                return $"line {index + 1} is '{was}' in the file and '{now}' in the answer.";
            }
        }

        return "the documents differ.";
    }

    // Dates stay the strings that the application wrote.
    private static JToken Parse(string text)
    {
        using var reader = new JsonTextReader(new StringReader(text)) { DateParseHandling = DateParseHandling.None };
        return JToken.Load(reader);
    }
}
