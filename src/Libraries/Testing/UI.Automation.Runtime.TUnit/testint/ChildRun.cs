using System.Diagnostics;
using System.IO.Abstractions;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using _42.Testing.UI.Automation.Runtime.Planning;
using _42.Testing.UI.Automation.Runtime.Reporting;

namespace _42.Testing.UI.Automation.Runtime.TUnit.IntegrationTests;

// A run of this executable as a child process with a filter for its [Explicit] samples, which only a filter that names
// them runs. It gets a working directory and an Execution:ArtifactsPath of its own (TUnit writes its report into the
// working directory under one fixed name), none of the parent's UITESTS_* variables, and Target:BaseUrl
// http://localhost:1, which nothing contacts, unless it runs without a target. Its folder stays in
// TestResults/children/<name> of the output for a look after a failure. With its reports it also writes a TRX file and the
// summary of a GitHub job (GITHUB_STEP_SUMMARY, a file of its own), and uploads nothing.
internal sealed class ChildRun
{
    private static readonly IFileSystem Files = new FileSystem();

    private static readonly TimeSpan Limit = TimeSpan.FromMinutes(3);

    // The data of TUnit's HTML report: gzip in base64 in a script element.
    private static readonly Regex HtmlData = new("<script id=\"report-data\"[^>]*>(?<data>[^<]+)</script>", RegexOptions.CultureInvariant);

    private readonly string directory;

    private ChildRun(int exitCode, string output, string directory)
    {
        ExitCode = exitCode;
        Output = output;
        this.directory = directory;
    }

    public int ExitCode { get; }

    // Its standard output, then its standard error.
    public string Output { get; }

    public string ArtifactsPath => ArtifactsOf(directory);

    // <ArtifactsPath>/<run id>: the one run of the child.
    public string RunDirectory => Files.Directory.GetDirectories(ArtifactsPath) is [var directory]
        ? directory
        : throw new InvalidOperationException($"The child has no single run in {ArtifactsPath}.\n{Output}");

    public static async Task<ChildRun> StartAsync(string name, string filter, bool withTarget, bool withReports = false)
    {
        var directory = Files.Path.Combine(AppContext.BaseDirectory, "TestResults", "children", name);
        if (Files.Directory.Exists(directory))
        {
            Files.Directory.Delete(directory, recursive: true);
        }

        var working = Files.Directory.CreateDirectory(Files.Path.Combine(directory, "working")).FullName;

        // Under 'dotnet exec' the process is the host, and the assembly is its first argument.
        var host = Environment.ProcessPath ?? throw new InvalidOperationException("The process has no path.");
        var info = new ProcessStartInfo(host)
        {
            WorkingDirectory = working,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        if (string.Equals(Files.Path.GetFileNameWithoutExtension(host), "dotnet", StringComparison.OrdinalIgnoreCase))
        {
            info.ArgumentList.Add(typeof(ChildRun).Assembly.Location);
        }

        foreach (var argument in new[] { "--treenode-filter", filter, "--no-ansi", "--no-progress" })
        {
            info.ArgumentList.Add(argument);
        }

        foreach (var key in info.Environment.Keys.Where(key => key.StartsWith("UITESTS_", StringComparison.OrdinalIgnoreCase)).ToArray())
        {
            info.Environment.Remove(key);
        }

        info.Environment["UITESTS_Execution__ArtifactsPath"] = ArtifactsOf(directory);
        if (withTarget)
        {
            info.Environment["UITESTS_Target__BaseUrl"] = "http://localhost:1";
        }

        if (withReports)
        {
            await PrepareReportsAsync(info, directory);
        }

        using var process = Process.Start(info) ?? throw new InvalidOperationException($"{host} did not start.");
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        using var limit = new CancellationTokenSource(Limit);
        try
        {
            await process.WaitForExitAsync(limit.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException($"The child run '{name}' did not end within {Limit.TotalMinutes} minutes.");
        }

        var text = $"{await output}\n{await error}";
        await Files.File.WriteAllTextAsync(Files.Path.Combine(directory, "output.txt"), text);
        return new ChildRun(process.ExitCode, text, directory);
    }

    // What the run wrote that a person or a tool reads, by name: "console", "trx", "html" (its data, not the page around
    // it), "json" (TUnit's), "summary" (the job's) and "results" (results.jsonl). Only of a run with its reports.
    public async Task<IReadOnlyDictionary<string, string>> ReadReportsAsync()
    {
        var html = await ReadReportAsync("*-report.html");
        var data = HtmlData.Match(html) is { Success: true } match
            ? match.Groups["data"].Value
            : throw new InvalidOperationException("The HTML report has no report-data.");
        await using var unzipped = new GZipStream(new MemoryStream(Convert.FromBase64String(data)), CompressionMode.Decompress);
        using var reader = new StreamReader(unzipped, Encoding.UTF8);

        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["console"] = Output,
            ["trx"] = await ReadReportAsync("*.trx"),
            ["html"] = await reader.ReadToEndAsync(),
            ["json"] = await ReadReportAsync("*.tunit-report.json"),
            ["summary"] = await Files.File.ReadAllTextAsync(SummaryOf(directory)),
            ["results"] = await Files.File.ReadAllTextAsync(PathOf(ResultsFile.FileName)),
        };
    }

    // The files of the run's folder with the text in them as it is, relative to the folder.
    public async Task<IReadOnlyList<string>> FilesWithAsync(string text)
    {
        var found = new List<string>();
        foreach (var path in Files.Directory.GetFiles(directory, "*", SearchOption.AllDirectories))
        {
            if ((await Files.File.ReadAllTextAsync(path)).Contains(text, StringComparison.Ordinal))
            {
                found.Add(Files.Path.GetRelativePath(directory, path));
            }
        }

        return found;
    }

    public ResultsFileContent ReadResults()
    {
        return ResultsFile.Read(Files, Files.Path.Combine(RunDirectory, ResultsFile.FileName));
    }

    public RunPlan ReadPlan()
    {
        return RunPlanFile.Read(Files, Files.Path.Combine(RunDirectory, RunPlanFile.FileName));
    }

    // A path in the run's folder.
    public string PathOf(params string[] parts)
    {
        return Files.Path.Combine([RunDirectory, .. parts]);
    }

    public bool Exists(params string[] parts)
    {
        var path = PathOf(parts);
        return Files.File.Exists(path) || Files.Directory.Exists(path);
    }

    // The folders of the run, relative to it, with / between their names.
    public IReadOnlyList<string> Folders()
    {
        return Files.Directory.GetDirectories(RunDirectory, "*", SearchOption.AllDirectories)
            .Select(path => Files.Path.GetRelativePath(RunDirectory, path).Replace('\\', '/'))
            .Order(StringComparer.Ordinal)
            .ToArray();
    }

    private static string ArtifactsOf(string directory)
    {
        return Files.Path.Combine(directory, "artifacts");
    }

    private static string ReportsOf(string directory)
    {
        return Files.Path.Combine(directory, "reports");
    }

    private static string SummaryOf(string directory)
    {
        return Files.Path.Combine(directory, "summary.md");
    }

    // TUnit writes the summary only into a file that exists, and only on GitHub.
    private static async Task PrepareReportsAsync(ProcessStartInfo info, string directory)
    {
        foreach (var argument in new[] { "--report-trx", "--results-directory", ReportsOf(directory) })
        {
            info.ArgumentList.Add(argument);
        }

        await Files.File.WriteAllTextAsync(SummaryOf(directory), string.Empty);
        info.Environment["GITHUB_ACTIONS"] = "true";
        info.Environment["GITHUB_STEP_SUMMARY"] = SummaryOf(directory);
        info.Environment["TUNIT_DISABLE_ARTIFACT_UPLOAD"] = "true";
        info.Environment["TUNIT_AGGREGATE_REPORTS"] = "off";
        info.Environment["TUNIT_GITHUB_REPORTER_STYLE"] = "collapsible";
    }

    private async Task<string> ReadReportAsync(string pattern)
    {
        return Files.Directory.GetFiles(ReportsOf(directory), pattern) is [var path]
            ? await Files.File.ReadAllTextAsync(path)
            : throw new InvalidOperationException($"The child has no single {pattern} in {ReportsOf(directory)}.\n{Output}");
    }
}
