using _42.Monorepo.Cli.Commands;
using LibGit2Sharp;

namespace _42.Monorepo.Cli.Operations
{
    public interface IGitRepositoryService
    {
        /// <summary>
        /// Opens the repository of the folder with the nearest <c>mrepo.json</c>.
        /// </summary>
        Repository BuildRepository();

        /// <summary>
        /// Opens the repository of the current folder, as git finds it. This needs no <c>mrepo.json</c> and no working tree.
        /// </summary>
        /// <exception cref="OutsideMonorepoException">The current folder is in no repository.</exception>
        Repository DiscoverRepository();
    }
}
