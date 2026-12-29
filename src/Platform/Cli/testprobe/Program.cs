using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading;

namespace _42.Platform.Cli.TestProbe;

// The command that the tests let sform run start. It prints one line of JSON to its standard output: the arguments that it
// does not know, the variables it is asked for (null when one is not set) and, with --input, its standard input.
//   --env <NAME>   the variable to print, any number of times; the others are never printed, as they are those of the
//                  machine
//   --input        read the standard input to its end
//   --exit <code>  end with this code instead of 0
//   --error <text> write the text to the standard error
//   --wait <file>  after the line, create the file with its process id, wait for SIGTERM or SIGINT (at most a minute),
//                  print the name of the signal and end with 7
//   --             every later argument is one to print
public static class Program
{
    private static readonly TimeSpan WaitLimit = TimeSpan.FromMinutes(1);

    public static int Main(string[] args)
    {
        // Plain UTF-8, whatever the code page of the console is.
        var utf8 = new UTF8Encoding(false);
        Console.OutputEncoding = utf8;

        var arguments = new List<string>();
        var variables = new Dictionary<string, string?>(StringComparer.Ordinal);
        var isInputRead = false;
        string? waiting = null;
        var exitCode = 0;

        for (var index = 0; index < args.Length; index++)
        {
            switch (args[index])
            {
                case "--env":
                    var name = args[++index];
                    variables[name] = Environment.GetEnvironmentVariable(name);
                    break;
                case "--input":
                    isInputRead = true;
                    break;
                case "--exit":
                    exitCode = int.Parse(args[++index], CultureInfo.InvariantCulture);
                    break;
                case "--error":
                    Console.Error.WriteLine(args[++index]);
                    break;
                case "--wait":
                    waiting = args[++index];
                    break;
                case "--":
                    arguments.AddRange(args[(index + 1)..]);
                    index = args.Length;
                    break;
                default:
                    arguments.Add(args[index]);
                    break;
            }
        }

        using var signalled = new ManualResetEventSlim();
        var received = string.Empty;
        using var terminate = waiting is not null ? PosixSignalRegistration.Create(PosixSignal.SIGTERM, Receive) : null;
        using var interrupt = waiting is not null ? PosixSignalRegistration.Create(PosixSignal.SIGINT, Receive) : null;

        Console.WriteLine(JsonSerializer.Serialize(
            new { arguments, variables, input = isInputRead ? Console.In.ReadToEnd() : null },
            new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));

        if (waiting is not null)
        {
            // Never there without its text.
            File.WriteAllText(waiting + ".tmp", Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
            File.Move(waiting + ".tmp", waiting);
            signalled.Wait(WaitLimit);
            Console.WriteLine(received);
            return 7;
        }

        return exitCode;

        void Receive(PosixSignalContext context)
        {
            context.Cancel = true;
            received = context.Signal.ToString();
            signalled.Set();
        }
    }
}
