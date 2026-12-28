using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Abstractions.TestingHelpers;
using _42.Platform.Cli.Services.Processes;
using Shouldly;
using Xunit;

namespace _42.Platform.Cli.UnitTests.Services.Processes;

public class CommandLauncherTests
{
    private static readonly string Tools = MockUnixSupport.Path(@"C:\tools");

    private readonly MockFileSystem _fileSystem = new(new Dictionary<string, MockFileData>
    {
        [MockUnixSupport.Path(@"C:\tools\node.exe")] = new(string.Empty),
        [MockUnixSupport.Path(@"C:\tools\npm.cmd")] = new(string.Empty),
    });

    [Fact]
    public void AProgram_GetsItsArgumentsAsAList()
    {
        CreateLauncher().TryPrepare("node", ["main.js", "a b"], out var command, out var problem).ShouldBeTrue();

        problem.ShouldBeNull();
        command!.FileName.ShouldBe(MockUnixSupport.Path(@"C:\tools\node.exe"));
        command.ArgumentList.ShouldBe(["main.js", "a b"]);
        command.Arguments.ShouldBeEmpty();
        command.WorkingDirectory.ShouldBeEmpty();
    }

    [Fact]
    public void ABatchFile_IsStartedByTheCmdOfTheSystem()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Skip("Batch files are those of Windows.");
        }

        CreateLauncher().TryPrepare("npm", ["run", "a b"], out var command, out _).ShouldBeTrue();

        command!.FileName.ShouldBe(Path.Combine(Environment.SystemDirectory, "cmd.exe"));
        command.ArgumentList.ShouldBeEmpty();
        command.Arguments.ShouldBe("/e:on /v:off /d /s /c \"\"C:\\tools\\npm.cmd\" run \"a b\"\"");
    }

    [Fact]
    public void ABatchFile_RefusesALineBreak_WithoutNamingTheArgument()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Skip("Batch files are those of Windows.");
        }

        CreateLauncher().TryPrepare("npm", ["s3cr3t\nvalue"], out var command, out var problem).ShouldBeFalse();

        command.ShouldBeNull();
        problem.ShouldBe(@"'C:\tools\npm.cmd' is a batch file, and Windows cannot pass an argument with a line break to one.");
    }

    [Theory]
    [InlineData("echo", "'echo' is no program on the PATH. A command of a shell needs its shell: sh -c \"...\", or cmd /c \"...\" on Windows.")]
    [InlineData("./missing", "There is no program './missing' that can be started.")]
    public void AProgramThatIsNotFound_IsNamed(string program, string expected)
    {
        CreateLauncher().TryPrepare(program, ["s3cr3t"], out var command, out var problem).ShouldBeFalse();

        command.ShouldBeNull();
        problem.ShouldBe(expected);
    }

    [Fact]
    public void Nothing_IsPending_BeforeALaunch()
    {
        var launcher = CreateLauncher();
        launcher.TryPrepare("node", [], out var command, out _).ShouldBeTrue();

        launcher.Pending.ShouldBeNull();
        launcher.Launch(command!);
        launcher.Pending.ShouldBeSameAs(command);
    }

    private CommandLauncher CreateLauncher()
    {
        return new CommandLauncher(_fileSystem, new CommandLocator(_fileSystem, name => name == "PATH" ? Tools : null, isWindows: true, _ => true));
    }
}
