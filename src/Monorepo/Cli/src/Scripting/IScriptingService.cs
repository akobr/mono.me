using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using _42.Monorepo.Cli.Model.Items;

namespace _42.Monorepo.Cli.Scripting
{
    public interface IScriptingService
    {
        bool HasScript(IScriptContext context);

        IEnumerable<string> GetAvailableScriptNames(IItem item);

        /// <summary>
        /// Finds a script of an item: its own, the one of the nearest item above it, the one of the repository, a script file,
        /// or else the one of its type.
        /// </summary>
        string? FindScript(IItem item, string scriptName);

        Task<int> ExecuteScriptAsync(IScriptContext context, CancellationToken cancellationToken = default);

        Task<int> ExecuteScriptAsync(
            string script,
            string? workingDirectory = null,
            Func<IDictionary<string, string?>, Task>? setEnvironmentVariables = null,
            CancellationToken cancellationToken = default);
    }
}
