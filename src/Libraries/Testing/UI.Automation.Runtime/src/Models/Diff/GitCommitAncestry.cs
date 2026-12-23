using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;

namespace _42.Testing.UI.Automation.Runtime.Models.Diff;

// Whether the change of a commit is in the history of head: as the commit itself, or as its copy after a rebase. git: runs
// git with the arguments and returns the exit code and the standard output; the git of the repository when null.
//
// Two steps: `git merge-base --is-ancestor <commit> <head>` answers 0 for an ancestor; 1 leads to `git cherry <head>
// <commit> <commit>^`, whose line "-" means that the same change is in the history of head under another id (pull
// requests are merged by rebase, so a published set's commit has a new id on main); a line "+", or none, is no ancestor.
// Any other exit code is Unknown (128 for a commit git does not know, or a shallow clone), and so is an exception, e.g.
// when git is not installed. A clone knows the commits of a merged pull request only by the remote's refs/pull/<n>/head,
// which nothing here fetches: the tools that run the diff do it before. An answer is kept for the next ask of the same
// pair.
public sealed class GitCommitAncestry(string repository, Func<IReadOnlyList<string>, (int ExitCode, string Output)>? git = null) : ICommitAncestry
{
    // How long one call of git may take.
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private readonly Func<IReadOnlyList<string>, (int ExitCode, string Output)> run = git ?? (arguments => Run(repository, arguments));
    private readonly ConcurrentDictionary<(string Commit, string Head), CommitAncestry> answers = new();

    public CommitAncestry Of(string commit, string head)
    {
        ArgumentNullException.ThrowIfNull(commit);
        ArgumentNullException.ThrowIfNull(head);

        var key = (commit.Trim(), head.Trim());
        return answers.GetOrAdd(key, pair => Ask(pair.Commit, pair.Head));
    }

    private static (int ExitCode, string Output) Run(string repository, IReadOnlyList<string> arguments)
    {
        // UTF-8, not the console's code page.
        var start = new ProcessStartInfo("git")
        {
            WorkingDirectory = repository,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start) ?? throw new InvalidOperationException("git did not start.");
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(Timeout))
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException($"git {string.Join(' ', arguments)} took longer than {Timeout.TotalSeconds:0} s.");
        }

        _ = error.GetAwaiter().GetResult();
        return (process.ExitCode, output.GetAwaiter().GetResult());
    }

    private CommitAncestry Ask(string commit, string head)
    {
        // An empty value, or one git would read as an option, is no commit.
        if (commit.Length == 0 || head.Length == 0 || commit.StartsWith('-') || head.StartsWith('-'))
        {
            return CommitAncestry.Unknown;
        }

        try
        {
            var (code, _) = run(["merge-base", "--is-ancestor", commit, head]);
            if (code == 0)
            {
                return CommitAncestry.Ancestor;
            }

            if (code != 1)
            {
                return CommitAncestry.Unknown;
            }

            var (cherryCode, lines) = run(["cherry", head, commit, $"{commit}^"]);
            if (cherryCode != 0)
            {
                return CommitAncestry.Unknown;
            }

            return lines.Split('\n').Any(line => line.TrimStart().StartsWith('-')) ? CommitAncestry.Ancestor : CommitAncestry.NotAncestor;
        }
        catch (Exception)
        {
            return CommitAncestry.Unknown;
        }
    }
}
