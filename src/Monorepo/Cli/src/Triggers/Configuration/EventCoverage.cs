using System;
using System.Collections.Generic;
using System.Linq;
using _42.Monorepo.Cli.Triggers.Snapshots;

namespace _42.Monorepo.Cli.Triggers.Configuration;

/// <summary>
/// Decides which declaration of one event is responsible for each item: the nearest one on the item or above it. Types come
/// after the items, so a workstead that declares an event replaces the jobs of all the projects below it.
/// </summary>
internal sealed class EventCoverage
{
    private readonly Dictionary<string, DeclaredEvent> _declarationsByCoveredItem;

    private EventCoverage(IReadOnlyList<DeclaredEvent> declarations)
    {
        Declarations = declarations;
        _declarationsByCoveredItem = declarations
            .SelectMany(declaration => declaration.CoveredItems.Select(item => (Item: item, Declaration: declaration)))
            .ToDictionary(pair => pair.Item, pair => pair.Declaration, StringComparer.Ordinal);
    }

    /// <summary>
    /// Gets the declarations in ordinal order of their items.
    /// </summary>
    public IReadOnlyList<DeclaredEvent> Declarations { get; }

    public static EventCoverage Create(string eventName, TriggersConfiguration configuration, RepositoryItems items)
    {
        var declarations = items.All
            .Select(item => (Item: item.Path, Found: FindOnItems(item.Path) ?? FindOnTypes(item.Path)))
            .Where(pair => pair.Found is not null)
            .GroupBy(pair => pair.Found!.Value.Item, pair => (pair.Item, pair.Found!.Value.Declaration))
            .OrderBy(group => group.Key.Path, StringComparer.Ordinal)
            .Select(group => new DeclaredEvent(group.Key, group.First().Declaration, group.Select(pair => pair.Item).ToList()))
            .ToList();

        return new EventCoverage(declarations);

        (RepositoryItem Item, EventDeclaration Declaration)? FindOnItems(string path)
        {
            foreach (var item in items.GetSelfAndAncestors(path))
            {
                if (GetDeclaration(item) is { IsOff: false } declaration)
                {
                    return (item, declaration);
                }
            }

            return null;
        }

        (RepositoryItem Item, EventDeclaration Declaration)? FindOnTypes(string path)
        {
            foreach (var item in items.GetSelfAndAncestors(path))
            {
                if (GetDeclaration(item) is null
                    && item.TypeKey is not null
                    && configuration.Types.GetValueOrDefault(item.TypeKey)?.Events.GetValueOrDefault(eventName) is { } declaration)
                {
                    return (item, declaration);
                }
            }

            return null;
        }

        EventDeclaration? GetDeclaration(RepositoryItem item)
        {
            return configuration.Items.GetValueOrDefault(item.Path)?.Events.GetValueOrDefault(eventName);
        }
    }

    /// <summary>
    /// Finds the declaration that is responsible for an item.
    /// </summary>
    public DeclaredEvent? Find(string item)
    {
        return _declarationsByCoveredItem.GetValueOrDefault(item);
    }
}
