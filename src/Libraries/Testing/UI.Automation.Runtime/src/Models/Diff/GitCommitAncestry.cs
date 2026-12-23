using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;

namespace _42.Testing.UI.Automation.Runtime.Models.Diff;

// Whether the change of a commit is in the history of head: as the commit itself, or as its copy after a rebase. git: runs
// git with the arguments and returns the exit code and the standard output; the git of the repository when null.
//
// Three steps:
// 1. `git merge-base --is-ancestor <commit> <head>` answers 0 for an ancestor, and 1 leads to the next step.
// 2. `git cherry <head> <commit> <commit>^`, whose line "-" means that the same change is in the history of head under
//    another id (pull requests are merged by rebase, so a published set's commit has a new id on main). Not for a merge
//    commit: its lines are those of the commits that it merged. A rebase leaves a merge out, so it has no copy.
// 3. git cherry compares the lines around a change too, so it misses a copy next to a line that another merge changed. A
//    rebase keeps the author, the author's date and the subject: a commit of the history of head with the same three is
//    the copy when it also changes the same lines. Without one the commit is no ancestor.
// Any other exit code is Unknown (128 for a commit git does not know), and so is an exception, e.g. when git is not
// installed. In a shallow clone the history of head ends early, so an ancestor that git knows is no ancestor there. A
// clone knows the commits of a merged pull request only by the remote's refs/pull/<n>/head, which nothing here fetches:
// the tools that run the diff do it before. An answer is kept for the next ask of the same pair.
public sealed class GitCommitAncestry(string repository, Func<IReadOnlyList<string>, (int ExitCode, string Output)>? git = null) : ICommitAncestry
{
    // What a rebase keeps: the author, the author's date and the subject.
    private const string IdentityFormat = "--format=%ae%x09%at%x09%s";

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

            if (lines.Split('\n').Any(line => line.TrimStart().StartsWith('-')))
            {
                return IsMerge(commit) ? CommitAncestry.NotAncestor : CommitAncestry.Ancestor;
            }

            return HasCopy(commit, head) ? CommitAncestry.Ancestor : CommitAncestry.NotAncestor;
        }
        catch (Exception)
        {
            return CommitAncestry.Unknown;
        }
    }

    // Whether the commit has more than one parent.
    private bool IsMerge(string commit)
    {
        return Answer(["rev-list", "--parents", "-1", commit, "--"]).Split(' ').Length > 2;
    }

    // Whether a commit that head has and the commit has not has its author, the author's date and the subject, and changes
    // the same lines. No date ends that walk: the clock of either machine may be wrong.
    private bool HasCopy(string commit, string head)
    {
        if (Identities(["-1", commit]) is not [var (_, identity)])
        {
            return false;
        }

        var copies = Identities([head, $"^{commit}"])
            .Where(candidate => string.Equals(candidate.Identity, identity, StringComparison.Ordinal))
            .ToList();
        if (copies.Count == 0)
        {
            return false;
        }

        var lines = ChangedLines(commit);
        return lines.Length > 0 && copies.Any(copy => string.Equals(ChangedLines(copy.Commit), lines, StringComparison.Ordinal));
    }

    // The commits of git rev-list with their identities: a line "commit <id>" and then the line of the format, each.
    private List<(string Commit, string Identity)> Identities(IReadOnlyList<string> arguments)
    {
        const string prefix = "commit ";
        var lines = Answer(["rev-list", IdentityFormat, .. arguments, "--"]).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        return lines
            .Zip(lines.Skip(1))
            .Where((pair, index) => index % 2 == 0 && pair.First.StartsWith(prefix, StringComparison.Ordinal))
            .Select(pair => (pair.First[prefix.Length..].Trim(), pair.Second.TrimEnd('\r')))
            .ToList();
    }

    // The files and the lines that the commit changes, without the lines around them, their numbers, the ids of the files'
    // contents and how much of a renamed file stayed; empty for a merge. A binary file has no lines: its contents' ids
    // stay, as they are all that tells two changes of it apart.
    private string ChangedLines(string commit)
    {
        var lines = Answer(["diff-tree", "-p", "-r", "--root", "--no-commit-id", "--no-color", "--no-ext-diff", "--no-textconv", "--find-renames", "--full-index", "--unified=0", commit, "--"]).Split('\n');
        return string.Join('\n', lines.Where((line, at) => !Array.Exists(["@@ ", "similarity index "], (string start) => line.StartsWith(start, StringComparison.Ordinal))
            && (!line.StartsWith("index ", StringComparison.Ordinal) || (at + 1 < lines.Length && lines[at + 1].StartsWith("Binary files ", StringComparison.Ordinal)))));
    }

    private string Answer(IReadOnlyList<string> arguments)
    {
        var (code, output) = run(arguments);
        return code == 0 ? output : throw new InvalidOperationException($"git {string.Join(' ', arguments)} ended with {code}.");
    }
}
