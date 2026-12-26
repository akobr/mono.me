using System;
using System.Diagnostics;
using System.Text.RegularExpressions;

namespace _42.Monorepo.Cli.Scripting
{
    /// <summary>
    /// Knows how each shell takes an in-line script, so that the script starts on every system and its exit code comes back.
    /// </summary>
    internal static partial class ScriptShell
    {
        public const string POWERSHELL = "powershell";
        public const string PWSH = "pwsh";
        public const string BASH = "bash";
        public const string SH = "sh";
        public const string CMD = "cmd";

        // Only comments can be before it. The group is atomic, so that no comment is given back and taken for the statement.
        [GeneratedRegex(@"\A(?>(?:[\s`]|#[^\r\n]*|<#.*?#>)*)using[\s`]+(namespace|module|assembly)\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.Singleline)]
        private static partial Regex UsingStatementRegex { get; }

        // PowerShell takes the curly ones for the straight one too.
        [GeneratedRegex(@"['\u2018-\u201B]", RegexOptions.CultureInvariant)]
        private static partial Regex SingleQuoteRegex { get; }

        /// <summary>
        /// Gets the shell to use: the configured one, or Windows PowerShell on Windows and PowerShell 7 elsewhere.
        /// </summary>
        public static string GetShell(string? configuredShell)
        {
            if (!string.IsNullOrWhiteSpace(configuredShell))
            {
                return configuredShell.Trim();
            }

            return OperatingSystem.IsWindows() ? POWERSHELL : PWSH;
        }

        public static bool IsPowerShell(string shell)
        {
            return GetKind(shell) is POWERSHELL or PWSH;
        }

        /// <exception cref="NotSupportedException">The shell cannot run the script; the message says why.</exception>
        public static ProcessStartInfo CreateStartInfo(string shell, string script)
        {
            ProcessStartInfo startInfo = new(shell)
            {
                UseShellExecute = false,
                CreateNoWindow = false,
            };

            switch (GetKind(shell))
            {
                case POWERSHELL:
                case PWSH:
                    Add("-NoLogo");

                    if (OperatingSystem.IsWindows())
                    {
                        // The default policy of Windows refuses script files, also the ones of tools such as npm.
                        Add("-ExecutionPolicy", "Bypass");
                    }

                    Add("-Command", WrapPowerShellScript(script));
                    break;

                case BASH:
                    Add("-eo", "pipefail", "-c", script);
                    break;

                case SH:
                    Add("-e", "-c", script);
                    break;

                case CMD:
                    if (script.AsSpan().IndexOfAny('\r', '\n') >= 0)
                    {
                        throw new NotSupportedException("The shell 'cmd' runs only the first line of a script; join the lines with '&&'.");
                    }

                    // No argument list: it escapes quotes as \", which cmd does not understand.
                    startInfo.Arguments = $"/d /s /c \"{script}\"";
                    break;

                default:
                    Add("-c", script);
                    break;
            }

            return startInfo;

            void Add(params string[] arguments)
            {
                foreach (var argument in arguments)
                {
                    startInfo.ArgumentList.Add(argument);
                }
            }
        }

        // PowerShell alone returns 1 for any failed native command, and 0 when another statement follows a failure.
        // - The exit code is reset, because a profile can leave one behind.
        // - The script is a block of its own, so that 'return' ends only the script, and 'param' is allowed. Its lines are
        //   separate, so that a comment at its end cannot swallow the bracket.
        // - The block is in a loop, because a 'break' outside of a loop would end everything, with the exit code 0.
        // - A 'using' statement has to be the first one of its script, so a script that starts with one becomes a script of its
        //   own. Not every script, because it is a call of a method, see the last point.
        // - No 'exit' at the end: it throws away a table that PowerShell has not written yet. Only where a policy of the machine
        //   limits the language, a method cannot be called.
        private static string WrapPowerShellScript(string script)
        {
            var block = UsingStatementRegex.IsMatch(script)
                ? $"([scriptblock]::Create('{SingleQuoteRegex.Replace(script, "$0$0")}'))"
                : $"{{\n{script}\n}}";

            return $$"""
                $ErrorActionPreference = 'Stop'
                $global:LASTEXITCODE = 0
                do {
                . {{block}}
                } while ($false)
                if ($ExecutionContext.SessionState.LanguageMode -ne 'FullLanguage') { exit $LASTEXITCODE }
                $Host.SetShouldExit($LASTEXITCODE)
                """;
        }

        // The name of the program, by both kinds of slashes: a plan for Windows can be made on Linux.
        private static string GetKind(string shell)
        {
            var name = shell[(shell.LastIndexOfAny(['/', '\\']) + 1)..];
            var extension = name.LastIndexOf('.');
            return (extension < 0 ? name : name[..extension]).ToLowerInvariant();
        }
    }
}
