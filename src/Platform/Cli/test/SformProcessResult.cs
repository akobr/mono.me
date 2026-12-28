using System;
using System.Collections.Generic;
using System.Linq;

namespace _42.Platform.Cli.UnitTests;

public sealed record SformProcessResult(int ExitCode, string Output, string Error)
{
    public IReadOnlyList<string> Lines => Output.Split('\n').Select(line => line.TrimEnd('\r')).ToList();

    public override string ToString()
    {
        return $"exit {ExitCode}{Environment.NewLine}stdout:{Environment.NewLine}{Output}{Environment.NewLine}stderr:{Environment.NewLine}{Error}";
    }
}
