using System;
using System.Collections.Generic;
using System.Linq;
using _42.Monorepo.Cli.Configuration;
using _42.Monorepo.Cli.Scripting;
using _42.Monorepo.Cli.Triggers.Snapshots;

namespace _42.Monorepo.Cli.Triggers.Configuration;

/// <summary>
/// Checks what the reader cannot know: whether the items and scripts of the configuration exist in the commit.
/// </summary>
internal static class TriggersConfigurationValidator
{
    private const string SCRIPT_EXTENSION = ".ps1";
    private const int MAXIMUM_NAMED_ITEMS = 3;

    public static IReadOnlyList<string> Validate(
        TriggersConfiguration configuration,
        ICommitSnapshot snapshot,
        RepositoryItems items,
        IReadOnlyDictionary<string, EventCoverage> coverages)
    {
        var errors = new List<string>();

        foreach (var item in configuration.Items.Values.Where(item => items.Find(item.Path) is null))
        {
            // A submodule is a file of the commit, and no item: its content is not known here.
            var exists = snapshot.HasFolder(item.Path) || snapshot.HasFile(item.Path);
            var similar = exists ? null : snapshot.FindIgnoringCase(item.Path);

            // An entry whose folder is gone does nothing, so it can stay. It is a mistake when it asks for something here, or when
            // only the case is wrong: then the real item is without its type and its events, and nobody would see it.
            if (similar is not null || item.Events.Count > 0 || item.Dependencies.Count > 0)
            {
                errors.Add($"{item.JsonPath}: there is no such item in the repository{(similar is null ? string.Empty : $"; did you mean '{similar}'?")}");
            }
        }

        foreach (var item in items.All)
        {
            foreach (var off in (configuration.Items.GetValueOrDefault(item.Path)?.Events.Values ?? []).Where(declaration => declaration.IsOff))
            {
                if (item.TypeKey is null || configuration.Types.GetValueOrDefault(item.TypeKey)?.Events.ContainsKey(off.Event) != true)
                {
                    errors.Add($"{off.JsonPath}: there is nothing to turn off, the type of the item ({item.TypeKey ?? "none"}) has no event '{off.Event}'");
                }
            }
        }

        var missingScripts = coverages.Values
            .SelectMany(coverage => coverage.Declarations)
            .Where(declared => !HasScript(declared.Item, declared.Declaration.Script, configuration, snapshot))
            .GroupBy(declared => (declared.Declaration.JsonPath, declared.Declaration.Script), declared => declared.Item.Path);

        foreach (var missing in missingScripts)
        {
            var paths = missing.ToList();
            var names = string.Join(", ", paths.Take(MAXIMUM_NAMED_ITEMS));
            var rest = paths.Count > MAXIMUM_NAMED_ITEMS ? $" and {paths.Count - MAXIMUM_NAMED_ITEMS} more" : string.Empty;
            errors.Add($"{missing.Key.JsonPath}: there is no script '{missing.Key.Script}' for {names}{rest}");
        }

        return errors.Select(error => $"{Constants.MONOREPO_CONFIG_JSON}: {error}").ToList();
    }

    /// <summary>
    /// Gets what is allowed but probably not meant.
    /// </summary>
    public static IEnumerable<string> GetNotes(TriggersConfiguration configuration)
    {
        // Without the type its events are gone too, and nobody would see it. The types of the tool need no entry.
        return configuration.Items.Values
            .Where(item => item.Type is not null
                && !configuration.Types.ContainsKey(item.Type)
                && item.Type is not (TypeKeys.UNKNOWN or TypeKeys.DOTNET_PROJECT or TypeKeys.DOTNET_WORKSTEAD or TypeKeys.SPECIAL))
            .Select(item => $"{Constants.MONOREPO_CONFIG_JSON}: {item.JsonPath}.type: there is no type '{item.Type}'"
                + (configuration.Types.Keys.Any(key => key.Equals(item.Type, StringComparison.OrdinalIgnoreCase)) ? ", only one in other case" : string.Empty));
    }

    // The same places as ScriptingService.FindScript, which reads the working tree: the nearest definition counts, and when it is
    // empty or there is none, the one of the type.
    private static bool HasScript(
        RepositoryItem item,
        string script,
        TriggersConfiguration configuration,
        ICommitSnapshot snapshot)
    {
        return !string.IsNullOrWhiteSpace(FindNearest())
            || (item.TypeKey is not null
                && configuration.Types.GetValueOrDefault(item.TypeKey)?.Scripts is { } typeScripts
                && !string.IsNullOrWhiteSpace(typeScripts.GetValueOrDefault(script)));

        string? FindNearest()
        {
            for (var folder = item.Path; folder.Length > 0 && folder != RepositoryPath.ROOT; folder = RepositoryPath.GetFolder(folder))
            {
                if (configuration.Items.GetValueOrDefault(folder)?.Scripts.TryGetValue(script, out var ownScript) == true)
                {
                    return ownScript;
                }
            }

            if (configuration.Items.GetValueOrDefault(RepositoryPath.ROOT)?.Scripts.TryGetValue(script, out var rootScript) == true)
            {
                return rootScript;
            }

            if (configuration.RepositoryScripts.TryGetValue(script, out var repositoryScript))
            {
                return repositoryScript;
            }

            return ScriptShell.IsPowerShell(ScriptShell.GetShell(configuration.Shell))
                && !script.Contains('/', StringComparison.Ordinal)
                && snapshot.FindIgnoringCase($"{Constants.SCRIPTS_DIRECTORY_REPO_PATH}/{script}{SCRIPT_EXTENSION}") is { } scriptFile
                && snapshot.HasFile(scriptFile)
                    ? scriptFile
                    : null;
        }
    }
}
