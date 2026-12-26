using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Abstractions;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using _42.Monorepo.Cli.Configuration;
using _42.Monorepo.Cli.Extensions;
using _42.Monorepo.Cli.Model;
using _42.Monorepo.Cli.Model.Items;
using _42.Monorepo.Cli.Operations.Strategies;
using Microsoft.Extensions.Options;

namespace _42.Monorepo.Cli.Scripting
{
    public class ScriptingService : IScriptingService
    {
        private readonly MonoRepoOptions _repositoryOptions;
        private readonly IFileSystem _fileSystem;
        private readonly IItemFullOptionsProvider _itemOptionsProvider;
        private readonly string _shell;
        private readonly ScriptTree _scriptTree;

        public ScriptingService(
            IFileSystem fileSystem,
            IOptions<MonoRepoOptions> repositoryOptions,
            IItemFullOptionsProvider itemOptionsProvider)
        {
            _repositoryOptions = repositoryOptions.Value;
            _fileSystem = fileSystem;
            _itemOptionsProvider = itemOptionsProvider;
            _shell = ScriptShell.GetShell(_repositoryOptions.Shell);
            _scriptTree = InitialiseScriptTree();
        }

        public bool HasScript(IScriptContext context)
        {
            if (string.IsNullOrWhiteSpace(context.ScriptName))
            {
                return !string.IsNullOrWhiteSpace(context.Script);
            }

            return _scriptTree.HasScript(context.Item.Record.RepoRelativePath, context.ScriptName);
        }

        public IEnumerable<string> GetAvailableScriptNames(IItem item)
        {
            return _scriptTree.GetAvailableScriptNames(item.Record.RepoRelativePath);
        }

        public string? FindScript(IItem item, string scriptName)
        {
            var script = _scriptTree.GetScript(item.Record.RepoRelativePath, scriptName);

            return string.IsNullOrWhiteSpace(script)
                ? _itemOptionsProvider.GetItemOptions(item.Record).Scripts.GetValueOrDefault(scriptName)
                : script;
        }

        public Task<int> ExecuteScriptAsync(IScriptContext context, CancellationToken cancellationToken = default)
        {
            var item = context.Item;
            var record = item.Record;
            var script = string.IsNullOrWhiteSpace(context.ScriptName)
                ? context.Script
                : _scriptTree.GetScript(record.RepoRelativePath, context.ScriptName);

            if (string.IsNullOrWhiteSpace(script))
            {
                return Task.FromResult(ExitCodes.ERROR_WRONG_INPUT);
            }

            script = PrepareScriptToExecute(script, context);
            return ExecuteScriptAsync(script, record.Path, SetEnvironment, cancellationToken);

            async Task SetEnvironment(IDictionary<string, string?> variables)
            {
                // paths
                var repoPath = MonorepoDirectoryFunctions.GetMonorepoRootDirectory();
                variables["MREPO_PATH_REPO"] = repoPath;
                variables["MREPO_PATH_ARTIFACTS"] = _fileSystem.Path.Combine(repoPath, ".artifacts");
                variables["MREPO_PATH"] = record.Path.NormalizePath();
                variables["MREPO_PATH_RELATIVE"] = item.Record.RepoRelativePath.NormalizePath();

                // versions
                var versions = await item.GetExactVersionsAsync(cancellationToken);
                variables["MREPO_VERSION"] = versions.SemVersion.ToString();
                variables["MREPO_VERSION_PACKAGE"] = versions.PackageVersion.ToString();
                variables["MREPO_VERSION_ASSEMBLY"] = versions.AssemblyVersion.ToString();
                variables["MREPO_VERSION_INFO"] = versions.AssemblyInformationalVersion;

                // item
                variables["MREPO_TYPE"] = Enum.GetName(item.Record.Type);
                variables["MREPO_NAME"] = item.Record.Name;
                variables["MREPO_FULL_NAME"] = await item.GetFullNameAsync(_itemOptionsProvider, _repositoryOptions);
                variables["MREPO_WORKSTEAD_NAME"] = item.Record.GetWorksteadName();

                if (item.Record.Type is RecordType.Project)
                {
                    variables["MREPO_PROJECT_PATH"] = ProjectStrategyHelper.GetProjectFilePath(item, _fileSystem);
                }

                foreach (var (name, value) in context.Environment)
                {
                    if (value is null)
                    {
                        variables.Remove(name);
                        continue;
                    }

                    variables[name] = value;
                }
            }
        }

        public async Task<int> ExecuteScriptAsync(
            string script,
            string? workingDirectory = null,
            Func<IDictionary<string, string?>, Task>? setEnvironmentVariables = null,
            CancellationToken cancellationToken = default)
        {
            ProcessStartInfo startInfo;

            try
            {
                startInfo = ScriptShell.CreateStartInfo(_shell, script);
            }
            catch (NotSupportedException exception)
            {
                await Console.Error.WriteLineAsync(exception.Message);
                return ExitCodes.ERROR_WRONG_INPUT;
            }

            startInfo.WorkingDirectory = workingDirectory.NormalizePath();

            if (setEnvironmentVariables is not null)
            {
                await setEnvironmentVariables(startInfo.Environment);
            }

            Console.WriteLine($"{startInfo.WorkingDirectory}> {script}"); // TODO [P2]

            try
            {
                using var process = Process.Start(startInfo);

                if (process is null)
                {
                    return ExitCodes.WARNING_ABORTED;
                }

                // Also for a process that has already ended: a quick script has an exit code too.
                await process.WaitForExitAsync(cancellationToken);
                return process.ExitCode;
            }
            catch (Win32Exception exception)
            {
                await Console.Error.WriteLineAsync($"The shell '{_shell}' did not start: {exception.Message} Set another one as repo.shell in {Constants.MONOREPO_CONFIG_JSON}.");
                return ExitCodes.ERROR_WRONG_INPUT;
            }
        }

        private string PrepareScriptToExecute(string script, IScriptContext context)
        {
            // TODO: [P2] Prepare script with arguments (parameter replacement, check for parameters)
            return script + ' ' + string.Join(' ', context.Args);
        }

        private ScriptTree InitialiseScriptTree()
        {
            var repository = MonorepoDirectoryFunctions.GetMonoRepository();

            if (!repository.IsValid)
            {
                return ScriptTree.Empty;
            }

            var rootNode = new ScriptTreeNode(repository.Name, null, _repositoryOptions.Scripts);
            var tree = new ScriptTree(rootNode);
            InitialiseScriptFiles(rootNode.ScriptMap, repository.Path);

            foreach (var itemOptions in _itemOptionsProvider.GetAllOptions())
            {
                var node = tree.GetOrCreateTargetNode(itemOptions.Path);
                node?.AddScripts(itemOptions.Scripts);
            }

            return tree;
        }

        private void InitialiseScriptFiles(Dictionary<string, string> target, string repositoryPath)
        {
            if (!ScriptShell.IsPowerShell(_shell))
            {
                return;
            }

            // In any case of the letters, also on Linux: what works on the machine of a developer should work in a CI job.
            // Without the attributes, because a name with a dot at its start is hidden there.
            var options = new EnumerationOptions { MatchCasing = MatchCasing.CaseInsensitive, AttributesToSkip = 0 };

            var scriptFiles = Constants.SCRIPTS_DIRECTORY_REPO_PATH
                .Split('/')
                .Aggregate(
                    new[] { repositoryPath }.AsEnumerable(),
                    (folders, name) => folders.SelectMany(folder => _fileSystem.Directory.GetDirectories(folder, name, options)))
                .SelectMany(folder => _fileSystem.Directory.GetFiles(folder, "*.ps1", options))
                .Order(StringComparer.Ordinal);

            foreach (var scriptFilePath in scriptFiles)
            {
                var scriptName = _fileSystem.Path.GetFileNameWithoutExtension(scriptFilePath);
                var script = $"& '{scriptFilePath.Replace("'", "''")}'";
                target.TryAdd(scriptName, script);
            }
        }
    }
}
