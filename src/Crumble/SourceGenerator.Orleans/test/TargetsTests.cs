using System.Diagnostics;
using System.Text.Json;
using _42.Crumble.SourceGenerator.Flow;
using Shouldly;
using Xunit;

namespace _42.Crumble.SourceGenerator.UnitTests;

/// <summary>What the targets file gives to the generator and to the compiler, asked from MSBuild itself.</summary>
public class TargetsTests
{
    [Theory]
    [InlineData]
    [InlineData("DesignTimeBuild=true", "SkipCompilerExecution=true")] // Visual Studio and the Roslyn language server
    [InlineData("BuildingByReSharper=true")] // a build started by Rider or ReSharper, which runs the compiler
    public async Task Sources_are_passed_as_additional_files(params string[] properties)
    {
        (await GetAdditionalFilesAsync(GeneratorRunner.PackageTargetsFile, properties)).ShouldBe(["Crumbs.cs"]);
    }

    [Theory]
    [InlineData(GeneratorRunner.PackageTargetsFile)]
    [InlineData(GeneratorRunner.SharedTargetsFile)]
    public async Task The_code_analysis_of_rider_gets_only_the_targets_file(string targetsFile)
    {
        // the values as Rider writes them
        var files = await GetAdditionalFilesAsync(targetsFile, "BuildingByReSharper=True", "SkipCompilerExecution=True");

        files.ShouldBe([targetsFile]);
        CrumbSourceGenerator.IsTargetsFile(targetsFile).ShouldBeTrue();
    }

    [Fact]
    public async Task The_compiler_takes_the_replaced_calls_and_the_interceptors_of_the_project()
    {
        var namespaces = await RunMsBuildAsync(GeneratorRunner.PackageTargetsFile, "-getProperty:InterceptorsNamespaces");

        namespaces.Trim().Split(';').ShouldBe(["Own.Namespace", FlowInterceptorEmitter.Namespace]);
    }

    private static async Task<string[]> GetAdditionalFilesAsync(string targetsFile, params string[] properties)
    {
        var output = await RunMsBuildAsync(targetsFile, ["-t:CrumbleCollectSources", "-getItem:AdditionalFiles", .. properties.Select(static property => $"-p:{property}")]);
        using var document = JsonDocument.Parse(output);

        return document.RootElement
            .GetProperty("Items")
            .GetProperty("AdditionalFiles")
            .EnumerateArray()
            .Select(static item => item.GetProperty("Filename").GetString() + item.GetProperty("Extension").GetString())
            .ToArray();
    }

    private static async Task<string> RunMsBuildAsync(string targetsFile, params string[] arguments)
    {
        var token = TestContext.Current.CancellationToken;
        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = AppContext.BaseDirectory,
            RedirectStandardOutput = true,
            UseShellExecute = false,
        };

        foreach (var argument in (string[])["msbuild", "Consumer.proj", $"-p:TargetsFile={targetsFile}", .. arguments])
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start)!;
        var output = await process.StandardOutput.ReadToEndAsync(token);
        await process.WaitForExitAsync(token);
        process.ExitCode.ShouldBe(0, output);
        return output;
    }
}
