using System.Linq;
using LibGit2Sharp;

namespace _42.Monorepo.Cli.Extensions
{
    public static class CommitExtensions
    {
        public static bool IsRelevantCommit(this Commit commit, string repoRelativePath)
        {
            if (!commit.Parents.Any())
            {
                return commit.Tree[repoRelativePath] is not null;
            }

            return commit.Parents.Any(p => IsRelevantCommit(commit, p, repoRelativePath));
        }

        private static bool IsRelevantCommit(Commit currentCommit, Commit oldCommit, string repoRelativePath)
        {
            var currentTree = currentCommit.Tree;
            var oldTree = oldCommit.Tree;

            var currentFolderEntry = currentTree[repoRelativePath];
            var oldFolderEntry = oldTree[repoRelativePath];

            if (currentFolderEntry is null)
            {
                return oldFolderEntry is not null;
            }

            if (oldFolderEntry is null)
            {
                return true;
            }

            // the id of a folder is made of its whole content, so a diff, which is much slower, is not needed
            return currentFolderEntry.Target.Id != oldFolderEntry.Target.Id;
        }
    }
}
