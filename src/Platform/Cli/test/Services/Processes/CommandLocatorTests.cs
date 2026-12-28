using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using _42.Platform.Cli.Services.Processes;
using Shouldly;
using Xunit;

namespace _42.Platform.Cli.UnitTests.Services.Processes;

public class CommandLocatorTests
{
    private readonly MockFileSystem _fileSystem = new(new Dictionary<string, MockFileData>(), P(@"C:\work"));
    private readonly HashSet<string> _withoutExecuteBit = [];

    // npm of Node: a shell script for Unix next to npm.cmd, which Windows cannot start.
    [Fact]
    public void OnWindows_TheFolderComesFirst_ThenTheExtension()
    {
        Add(@"C:\node\npm", @"C:\node\npm.cmd", @"C:\later\npm.exe");

        Windows($"{P(@"C:\empty")};\"{P(@"C:\node")}\";{P(@"C:\later")}").Find("npm").ShouldBe(P(@"C:\node\npm.cmd"));
    }

    [Theory]
    [InlineData("python3.12", @"C:\tools\python3.12.exe")]
    [InlineData("node.exe", @"C:\tools\node.exe")]
    [InlineData("NODE.EXE", @"C:\tools\NODE.EXE")]
    [InlineData("script.py", null)]
    [InlineData("script", null)]
    [InlineData("missing", null)]
    [InlineData("", null)]
    public void OnWindows_OnlyWhatTheSystemStarts_IsFound(string program, string? expected)
    {
        Add(@"C:\tools\python3.12.exe", @"C:\tools\node.exe", @"C:\tools\NODE.EXE", @"C:\tools\script.py", @"C:\tools\script.js");

        Windows(P(@"C:\tools"), ".JS;.PY;.EXE;.CMD").Find(program).ShouldBe(expected is null ? null : P(expected));
    }

    // Process.Start would look there first; a program of the current folder needs its folder, as in a shell of Unix.
    [Fact]
    public void TheCurrentFolder_IsNotOnThePath()
    {
        Add(@"C:\work\npm.cmd", @"C:\work\bin\tool.exe");

        Windows(P(@"C:\tools")).Find("npm").ShouldBeNull();
        Windows(P(@"C:\tools")).Find(P(@".\npm")).ShouldBe(P(@"C:\work\npm.cmd"));
        Windows(null).Find(P(@"bin\tool")).ShouldBe(P(@"C:\work\bin\tool.exe"));
    }

    // Unix folders have no drive letter, so the test runs on Windows too.
    [Fact]
    public void OnUnix_AFileWithoutTheExecuteBit_IsSkipped()
    {
        var first = _fileSystem.Path.Combine("/opt/bin", "node");
        var second = _fileSystem.Path.Combine("/usr/bin", "node");
        _fileSystem.AddFile(first, new MockFileData(string.Empty));
        _fileSystem.AddFile(second, new MockFileData(string.Empty));
        _withoutExecuteBit.Add(first);

        Unix("/opt/bin:/usr/bin").Find("node").ShouldBe(_fileSystem.Path.GetFullPath(second));
        Unix("/opt/bin").Find("node").ShouldBeNull();
    }

    // A name of Unix may hold a backslash, a space at its end and a quote.
    [Theory]
    [InlineData("/opt/tools ", "node")]
    [InlineData("/opt/\"tools\"", "node")]
    [InlineData("/opt/tools", "my\\tool")]
    public void OnUnix_ANameStaysAsItIs(string folder, string program)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no such names.");
        var file = _fileSystem.Path.Combine(folder, program);
        _fileSystem.AddFile(file, new MockFileData(string.Empty));

        Unix($"/usr/bin:{folder}").Find(program).ShouldBe(file);
    }

    // The bits of the owner count for the owner, whatever others may do.
    [Fact]
    public void OnUnix_AFileThatOnlyOthersMayStart_IsSkipped()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows() || Environment.IsPrivilegedProcess, "Windows has no execute bits, and root may start a file with any.");
        var folder = Directory.CreateTempSubdirectory("sform-locator-");

        try
        {
            var file = Path.Combine(folder.FullName, "tool");
            File.WriteAllText(file, "#!/bin/sh");
            var locator = new CommandLocator(new FileSystem(), name => name == "PATH" ? folder.FullName : null);

            File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute);
            locator.Find("tool").ShouldBeNull();

            File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserExecute);
            locator.Find("tool").ShouldBe(file);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    private static string P(string path) => MockUnixSupport.Path(path);

    private void Add(params string[] files)
    {
        foreach (var file in files)
        {
            _fileSystem.AddFile(P(file), new MockFileData(string.Empty));
        }
    }

    private CommandLocator Windows(string? path, string? extensions = null)
    {
        return Create(path, extensions, isWindows: true);
    }

    private CommandLocator Unix(string? path)
    {
        return Create(path, null, isWindows: false);
    }

    private CommandLocator Create(string? path, string? extensions, bool isWindows)
    {
        return new CommandLocator(
            _fileSystem,
            name => name switch { "PATH" => path, "PATHEXT" => extensions, _ => throw new InvalidOperationException(name) },
            isWindows,
            file => !_withoutExecuteBit.Contains(file));
    }
}
