using System;
using _42.Monorepo.Cli.Commands;
using LibGit2Sharp;

namespace _42.Monorepo.Cli.Operations
{
    public class GitRepositoryService : IGitRepositoryService
    {
        private readonly Lazy<string> _repositoryPath;

        public GitRepositoryService()
        {
            _repositoryPath = new Lazy<string>(MonorepoDirectoryFunctions.GetMonorepoRootDirectory);
        }

        public Repository BuildRepository()
        {
            return new Repository(_repositoryPath.Value);
        }

        public Repository DiscoverRepository()
        {
            var path = Repository.Discover(Environment.CurrentDirectory)
                ?? throw new OutsideMonorepoException("The current folder is in no git repository.");

            return new Repository(path);
        }
    }
}
