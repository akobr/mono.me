using System.Diagnostics;
using System.Text.Json;
using Shouldly;
using Xunit;

namespace _42.Crumble.SourceGenerator.UnitTests;

/// <summary>What the targets file passes to the generator as additional files, asked from MSBuild itself.</summary>
public class TargetsTests
{
    [Theory]
    [InlineData]
    [InlineData("DesignTimeBuild=true", "SkipCompilerExecution=true")] // Visual Studio and the Roslyn language server
    [InlineData("BuildingByReSharper=true")] // a build started by Rider or ReSharper, which runs the compiler
    public async Task Sources_are_passed_as_additional_files(params string[] properties)
    {
        (await GetAdditionalFilesAsync(properties)).ShouldBe(["Crumbs.cs"]);
    }

    [Fact]
    public async Task The_code_analysis_of_rider_gets_only_the_marker()
    {
        // the values as Rider writes them
        var files = await GetAdditionalFilesAsync("BuildingByReSharper=True", "SkipCompilerExecution=True");

        files.ShouldBe([GrainSourceGenerator.ReadsCompilationFileName]);
    }

    private static async Task<string[]> GetAdditionalFilesAsync(params string[] properties)
    {
        var token = TestContext.Current.CancellationToken;
        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = AppContext.BaseDirectory,
            RedirectStandardOutput = true,
            UseShellExecute = false,
        };

        string[] arguments = ["msbuild", "Consumer.proj", "-t:CrumbleCollectSources", "-getItem:AdditionalFiles", .. properties.Select(static property => $"-p:{property}")];

        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start)!;
        var output = await process.StandardOutput.ReadToEndAsync(token);
        await process.WaitForExitAsync(token);
        process.ExitCode.ShouldBe(0, output);

        using var document = JsonDocument.Parse(output);

        return document.RootElement
            .GetProperty("Items")
            .GetProperty("AdditionalFiles")
            .EnumerateArray()
            .Select(static item => item.GetProperty("Filename").GetString() + item.GetProperty("Extension").GetString())
            .ToArray();
    }
}
