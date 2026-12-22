using System.Diagnostics;
using System.IO.Abstractions;
using _42.Testing.UI.Automation.Runtime.Planning;
using _42.Testing.UI.Automation.Runtime.Reporting;

namespace _42.Testing.UI.Automation.Runtime.TUnit.IntegrationTests;

// A run of this executable as a child process with a filter for its [Explicit] samples, which only a filter that names
// them runs. It gets a working directory and an Execution:ArtifactsPath of its own (TUnit writes its report into the
// working directory under one fixed name), none of the parent's UITESTS_* variables, and Target:BaseUrl
// http://localhost:1, which nothing contacts, unless it runs without a target. Its folder stays in
// TestResults/children/<name> of the output for a look after a failure.
internal sealed class ChildRun
{
    private static readonly IFileSystem Files = new FileSystem();

    private static readonly TimeSpan Limit = TimeSpan.FromMinutes(3);

    private ChildRun(int exitCode, string output, string artifactsPath)
    {
        ExitCode = exitCode;
        Output = output;
        ArtifactsPath = artifactsPath;
    }

    public int ExitCode { get; }

    // Its standard output, then its standard error.
    public string Output { get; }

    public string ArtifactsPath { get; }

    // <ArtifactsPath>/<run id>: the one run of the child.
    public string RunDirectory => Files.Directory.GetDirectories(ArtifactsPath) is [var directory]
        ? directory
        : throw new InvalidOperationException($"The child has no single run in {ArtifactsPath}.\n{Output}");

    public static async Task<ChildRun> StartAsync(string name, string filter, bool withTarget)
    {
        var directory = Files.Path.Combine(AppContext.BaseDirectory, "TestResults", "children", name);
        if (Files.Directory.Exists(directory))
        {
            Files.Directory.Delete(directory, recursive: true);
        }

        var working = Files.Directory.CreateDirectory(Files.Path.Combine(directory, "working")).FullName;
        var artifacts = Files.Path.Combine(directory, "artifacts");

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

        info.Environment["UITESTS_Execution__ArtifactsPath"] = artifacts;
        if (withTarget)
        {
            info.Environment["UITESTS_Target__BaseUrl"] = "http://localhost:1";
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
        return new ChildRun(process.ExitCode, text, artifacts);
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
}
