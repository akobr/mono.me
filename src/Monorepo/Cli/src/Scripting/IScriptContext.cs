using System.Collections.Generic;
using _42.Monorepo.Cli.Model.Items;

namespace _42.Monorepo.Cli.Scripting
{
    public interface IScriptContext
    {
        string? ScriptName { get; }

        string? Script { get; }

        IItem Item { get; }

        IReadOnlyList<string> Args { get; }

        /// <summary>
        /// Gets additional environment variables of the script; a variable without a value is removed from the environment.
        /// </summary>
        IReadOnlyDictionary<string, string?> Environment { get; }
    }
}
