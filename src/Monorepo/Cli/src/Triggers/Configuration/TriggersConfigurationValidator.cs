using System;
using System.Collections.Generic;
using System.Linq;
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
            // An entry without a folder does nothing today either. With events or dependencies it is a mistake.
            if (item.Events.Count > 0 || item.Dependencies.Count > 0)
            {
                errors.Add($"{item.JsonPath}: there is no such item in the repository");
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
            .Where(declared => !HasScript(declared.Item, declared.Declaration.Script, configuration, snapshot, items))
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
        // Without the type its events are gone too, and nobody would see it.
        return configuration.Items.Values
            .Where(item => item.Type is not null
                && !configuration.Types.ContainsKey(item.Type)
                && configuration.Types.Keys.Any(key => key.Equals(item.Type, StringComparison.OrdinalIgnoreCase)))
            .Select(item => $"{Constants.MONOREPO_CONFIG_JSON}: {item.JsonPath}.type: there is no type '{item.Type}', only one in other case");
    }

    // The same places as ScriptingService.FindScript, which reads the working tree.
    private static bool HasScript(
        RepositoryItem item,
        string script,
        TriggersConfiguration configuration,
        ICommitSnapshot snapshot,
        RepositoryItems items)
    {
        return items.GetSelfAndAncestors(item.Path).Any(ancestor => configuration.Items.GetValueOrDefault(ancestor.Path)?.Scripts.Contains(script) == true)
            || configuration.RepositoryScripts.Contains(script)
            || (item.TypeKey is not null && configuration.Types.GetValueOrDefault(item.TypeKey)?.Scripts.Contains(script) == true)
            || snapshot.Files.Any(file => file.Equals($"{Constants.SCRIPTS_DIRECTORY_REPO_PATH}/{script}{SCRIPT_EXTENSION}", StringComparison.OrdinalIgnoreCase));
    }
}
