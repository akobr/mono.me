using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Globalization;
using System.IO.Abstractions;
using System.Linq;
using _42.Platform.Storyteller.ConfigurationFormats;

namespace _42.Platform.Cli.Commands.Configuration;

// What sform never gives to a program as a variable, whether story config export writes it to GITHUB_ENV
// (GitHubEnvironmentFile, which adds the names of the runner) or run starts a command with it.
// Names that decide what a program loads, how a tool runs, or where sform itself sends a sign-in: the names come from the
// authors of the configuration, who must not choose what runs on the machine of its reader. No list of such names is
// complete (MSBuild reads every variable).
internal static class VariableRules
{
    // NAME=value, the limit of Windows, below the 128 KiB of Linux.
    public const int MaxVariableLength = 32_767;

    // The file that an interactive sh, dash or bash in POSIX mode runs first; it expands the value, commands in it included.
    public const string ShellStartupFile = "ENV";

    private static readonly FrozenSet<string> Names = new[]
    {
        "NODE_OPTIONS", "PATH", "HOME", "SHELL", "BASH_ENV", "ZDOTDIR", "XDG_CONFIG_HOME", "CDPATH", "IFS", "PS0", "PS1",
        "PS2", "PS4", "PROMPT_COMMAND", "SHELLOPTS", "BASHOPTS", "GLOBIGNORE", "CLASSPATH", "CC", "CXX", "MAKEFLAGS",
        "JAVA_TOOL_OPTIONS", "_JAVA_OPTIONS", "JDK_JAVA_OPTIONS", "JAVA_OPTS", "MAVEN_OPTS", "GRADLE_OPTS", "SBT_OPTS",
        "PYTHONPATH", "PYTHONSTARTUP", "PYTHONHOME", "PERL5OPT", "PERL5LIB", "PERLLIB", "RUBYOPT", "RUBYLIB",
        "NODE_PATH", "NODE_EXTRA_CA_CERTS", "NODE_TLS_REJECT_UNAUTHORIZED", "LUA_INIT", "RUSTC_WRAPPER", "HTTP_PROXY", "HTTPS_PROXY", "ALL_PROXY", "NO_PROXY",
        "SSL_CERT_FILE", "SSL_CERT_DIR", "REQUESTS_CA_BUNDLE", "CURL_CA_BUNDLE", "GOFLAGS", "GOPROXY", "GONOSUMDB",
        "GOSUMDB", "GOINSECURE", "RESTORESOURCES", "KUBECONFIG", "PATHEXT", "COMSPEC", "PSMODULEPATH", "GCONV_PATH",
        "LOCPATH", "HOSTALIASES", "OPENSSL_CONF", "OPENSSL_ENGINES", "OPENSSL_MODULES", "PYTHONUSERBASE",
        "PYTHONBREAKPOINT", "PHPRC", "PHP_INI_SCAN_DIR", "GEM_HOME", "GEM_PATH", "GEMRC", "RUBYGEMS_GEMDEPS",
        "BUNDLER_SETUP", "BUNDLE_GEMFILE", "BUNDLE_PATH", "BUNDLE_CONFIG", "BUNDLE_APP_CONFIG", "BUNDLE_USER_CONFIG",
        "BUNDLE_USER_HOME", "BUNDLE_USER_PLUGIN", "COR_ENABLE_PROFILING",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private static readonly string[] Prefixes =
    [
        "LD_", "DYLD_", "BASH_FUNC_", "DOTNET_", "COREHOST_", "CORECLR_", "COR_PROFILER", "COMPLUS_", "MSBUILD", "NUGET_",
        "NPM_CONFIG_", "YARN_", "BUN_", "DENO_", "PIP_", "BUNDLE_MIRROR__", "CARGO_", "DOCKER_", "GIT_", "STORYTELLER_",
        "SFORM_",
    ];

    // The names compare without regard to case, prefix included.
    public static bool IsReserved(string name)
    {
        return Names.Contains(name)
            || Prefixes.Any(prefix => name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
    }

    // ENV as a shell means it, a file next to it included. A plain word is the name of an environment, which many
    // configurations have there.
    public static bool IsShellStartupFile(EnvironmentVariable variable)
    {
        return variable.Name.Equals(ShellStartupFile, StringComparison.OrdinalIgnoreCase)
            && variable.Value.Any(character => !char.IsLetterOrDigit(character) && character is not ('-' or '_'));
    }

    // A plain word is a file too when the folder has one, such as deploy or Makefile: the shell needs no ./ in front of it. The
    // command starts in the folder of sform. A folder named production is none.
    public static bool IsShellStartupFileHere(EnvironmentVariable variable, IFileSystem fileSystem)
    {
        return variable.Name.Equals(ShellStartupFile, StringComparison.OrdinalIgnoreCase)
            && !IsShellStartupFile(variable)
            && fileSystem.File.Exists(variable.Value);
    }

    // The values no variable can hold, one message per reason, by names and paths only.
    public static IEnumerable<string> FindInvalidValues(IReadOnlyList<EnvironmentVariable> variables)
    {
        var nul = variables.Where(variable => variable.Value.Contains('\0', StringComparison.Ordinal)).ToList();

        if (nul.Count > 0)
        {
            yield return $"These values contain U+0000, which a variable cannot hold: {Describe(nul)}.";
        }

        var tooLong = variables.Where(variable => variable.Name.Length + 1 + variable.Value.Length > MaxVariableLength).ToList();

        if (tooLong.Count > 0)
        {
            yield return $"These variables are longer than {MaxVariableLength.ToString("N0", CultureInfo.InvariantCulture)} characters as NAME=value, the limit of Windows: {Describe(tooLong)}.";
        }
    }

    // NAME ($.path), never a value.
    public static string Describe(IEnumerable<EnvironmentVariable> variables)
    {
        return string.Join(", ", variables.Select(variable => variable.ToString()));
    }
}
