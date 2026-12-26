using System;
using System.Collections.Generic;
using System.Linq;

namespace _42.Monorepo.Cli.Triggers.Planning;

/// <summary>
/// The items that a list of changed files affects.
/// </summary>
/// <param name="Items">The items by their paths, in ordinal order.</param>
/// <param name="IgnoredFiles">The files that affect nothing by the configuration.</param>
public sealed record AffectedItems(IReadOnlyDictionary<string, AffectedItem> Items, IReadOnlyList<string> IgnoredFiles)
{
    public static AffectedItems None { get; } = new(new Dictionary<string, AffectedItem>(), []);

    public static AffectedItems Create(IEnumerable<AffectedItem> items)
    {
        return new AffectedItems(
            new SortedDictionary<string, AffectedItem>(items.ToDictionary(item => item.Path), StringComparer.Ordinal),
            []);
    }

    /// <summary>
    /// Merges two results; an item in both has the reasons of both.
    /// </summary>
    public AffectedItems Union(AffectedItems other)
    {
        return Create(Items.Values
            .Concat(other.Items.Values)
            .GroupBy(item => item.Path, StringComparer.Ordinal)
            .Select(group => new AffectedItem(group.Key, group.SelectMany(item => item.Reasons).Distinct().ToList())));
    }
}
