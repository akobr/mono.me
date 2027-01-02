using System.Collections.Generic;
using System.Threading.Tasks;

namespace _42.Monorepo.Cli.Processes;

/// <summary>
/// Starts other programs, such as git. They cannot ask anything, because their input is closed.
/// </summary>
public interface IProcessRunner
{
    /// <param name="program">The name of the program, which is found by the variable PATH.</param>
    /// <param name="arguments">The arguments as they are, nothing in them is read by a shell.</param>
    /// <param name="workingDirectory">The folder to start the program in.</param>
    /// <param name="environment">The variables to add to the ones of this process.</param>
    /// <exception cref="ProcessNotFoundException">The program is not installed.</exception>
    Task<ProcessResult> RunAsync(
        string program,
        IReadOnlyList<string> arguments,
        string workingDirectory,
        IReadOnlyDictionary<string, string> environment);
}
