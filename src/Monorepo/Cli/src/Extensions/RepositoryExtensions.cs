using System;
using System.Collections.Generic;
using System.Linq;
using LibGit2Sharp;

namespace _42.Monorepo.Cli.Extensions
{
    public static class RepositoryExtensions
    {
        /// <summary>
        /// Gets the local branches that stop git from creating a branch: the same one, and every branch above or below it.
        /// Git keeps the branch 'release/v.1.0.0' as a file in the folder 'release', so there can be no branch 'release'.
        /// </summary>
        public static IReadOnlyList<string> GetBranchesInTheWayOf(this IRepository repository, string branchName)
        {
            // 'Release' and 'release' can be the same file. The setting alone is not enough: LibGit2Sharp does not find it
            // in a linked worktree, and a user can switch it off.
            var isCaseIgnored = OperatingSystem.IsWindows()
                || OperatingSystem.IsMacOS()
                || repository.Config.GetValueOrDefault("core.ignorecase", false);
            var comparison = isCaseIgnored ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

            // Not Refs.FromGlob, which throws for a file with an invalid name, such as the copy 'main 2' of a sync tool.
            return repository.Branches
                .Where(branch => !branch.IsRemote)
                .Select(branch => branch.FriendlyName)
                .Where(name => IsSameOrAbove(name, branchName, comparison) || IsSameOrAbove(branchName, name, comparison))
                .ToList();
        }

        private static bool IsSameOrAbove(string upperName, string lowerName, StringComparison comparison)
        {
            return $"{lowerName}/".StartsWith($"{upperName}/", comparison);
        }
    }
}
