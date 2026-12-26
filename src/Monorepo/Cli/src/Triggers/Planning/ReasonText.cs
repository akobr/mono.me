using System;
using System.Collections.Generic;
using System.Linq;

namespace _42.Monorepo.Cli.Triggers.Planning;

/// <summary>
/// Says in words why something is affected.
/// </summary>
internal static class ReasonText
{
    private const int SHORT_COMMIT_LENGTH = 7;

    public static string DescribeCommit(string id, string subject)
    {
        return $"{Shorten(id)} \"{subject}\"";
    }

    public static string Shorten(string commit)
    {
        return commit.Length > SHORT_COMMIT_LENGTH ? commit[..SHORT_COMMIT_LENGTH] : commit;
    }

    /// <summary>
    /// Describes one step: the reason itself, without the reasons of the item it comes from.
    /// </summary>
    public static string Describe(TriggerReason reason, Func<string, string?> findSubject)
    {
        return reason.Kind switch
        {
            ReasonKind.Changed => $"{reason.File} changed{InCommit()}",
            ReasonKind.Input => $"it reads {reason.File}, which changed{InCommit()}",
            ReasonKind.Shared => $"every item uses {reason.File}, which changed{InCommit()}",
            ReasonKind.Inherited => $"{reason.File} applies to it and changed{InCommit()}",
            ReasonKind.Dependency => $"{reason.From} uses {reason.Via}",
            ReasonKind.Everything => "the range of commits is unknown, so every item counts as affected",
            ReasonKind.Release => $"it is released{InCommit()}",
            ReasonKind.Requested => $"it is requested{InCommit()}",
            _ => throw new ArgumentOutOfRangeException(nameof(reason), reason.Kind, null),
        };

        string InCommit()
        {
            if (reason.Commit is null)
            {
                return string.Empty;
            }

            return findSubject(reason.Commit) is { } subject
                ? $" in {DescribeCommit(reason.Commit, subject)}"
                : $" in {Shorten(reason.Commit)}";
        }
    }

    /// <summary>
    /// Follows the reasons of an item to the change they started from. Every step is one reason; the first one is of the item.
    /// </summary>
    public static IEnumerable<TriggerReason> Follow(TriggerReason reason, IReadOnlyDictionary<string, AffectedItem> items)
    {
        // The guard is for a plan file that somebody edited; a calculated chain has an end.
        for (var steps = 0; steps <= items.Count; steps++)
        {
            yield return reason;

            if (reason.Via is null || !items.TryGetValue(reason.Via, out var item) || item.Reasons.Count < 1)
            {
                yield break;
            }

            reason = GetFirst(item);
        }
    }

    /// <summary>
    /// Describes the whole chain of the first reason of an item.
    /// </summary>
    public static string DescribeChain(AffectedItem item, IReadOnlyDictionary<string, AffectedItem> items, Func<string, string?> findSubject)
    {
        return string.Join("; ", Follow(GetFirst(item), items).Select(reason => Describe(reason, findSubject)));
    }

    /// <summary>
    /// Finds the item whose reason is the easiest to understand: a change says more than the use of something that changed.
    /// </summary>
    public static AffectedItem FindClearest(IReadOnlyList<AffectedItem> items)
    {
        return items.FirstOrDefault(item => item.Reasons.Any(IsDirect)) ?? items[0];
    }

    // An item that changed itself ends the chain, also when it uses something else that changed.
    private static TriggerReason GetFirst(AffectedItem item)
    {
        return item.Reasons.FirstOrDefault(IsDirect) ?? item.Reasons[0];
    }

    private static bool IsDirect(TriggerReason reason)
    {
        return reason.Kind is not ReasonKind.Dependency;
    }
}
