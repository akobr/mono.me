using _42.Platform.Cli.AutomationTests.Data;
using _42.Platform.Cli.AutomationTests.Fixtures;
using _42.Testing.UI.Automation.Runtime.Data;
using _42.Testing.UI.Automation.Runtime.Models;

namespace _42.Platform.Cli.AutomationTests.SelfTests;

// The annotations of the shared view of the query cases (QueryAnnotations), without a target: 16 keys, each after its
// ancestors, the same names for the same seed, and per case what its query must return, worked out from the set itself,
// so a key added to the set that a query would also find fails here and not against a target.
[Category(CliCategories.SelfTest)]
public sealed class QueryAnnotationsSelfTests
{
    private const string RunId = "20261222-101500-abcd";

    private static readonly QueryAnnotations Annotations = Create(7);

    [Test]
    public async Task TheKeys_AreSixteen_AllDifferent_EachAfterItsAncestors()
    {
        var keys = Annotations.Keys;

        await Assert.That(keys.Count).IsEqualTo(16);
        await Assert.That(keys.Distinct(StringComparer.Ordinal).Count()).IsEqualTo(16);
        foreach (var (key, index) in keys.Select((item, position) => (item, position)))
        {
            foreach (var ancestor in AncestorsOf(key))
            {
                var at = keys.ToList().IndexOf(ancestor);
                await Assert.That(at).IsGreaterThanOrEqualTo(0).Because($"{key} needs {ancestor} in the set");
                await Assert.That(at).IsLessThan(index).Because($"{key} comes after its ancestor {ancestor}");
            }
        }
    }

    [Test]
    public async Task TheSameSeed_GivesTheSameNames_AndAnotherSeedOthers()
    {
        await Assert.That(Create(7).Keys).IsEquivalentTo(Annotations.Keys);
        await Assert.That(Create(7).Placeholders).IsEquivalentTo(Annotations.Placeholders);
        await Assert.That(Create(8).Keys.Intersect(Annotations.Keys, StringComparer.Ordinal)).IsEmpty();
    }

    // What each case's query returns from the set, by the rules of story's queries: a name query by the last part of the
    // keys of its type, -u the usages of the queried subject or responsibility, --executions the executions of the
    // responsibility, -d every key below the annotation.
    [Test]
    public async Task EachQuery_FindsInTheSet_WhatItsCaseExpects()
    {
        var keys = Annotations.Keys;

        // 251: one responsibility and one subject of the common name.
        await Assert.That(Named(keys, CliData.Responsibility, Annotations.CommonName)).IsEquivalentTo(new[] { Annotations.NamedResponsibility });
        await Assert.That(Named(keys, CliData.Subject, Annotations.CommonName)).IsEquivalentTo(new[] { Annotations.NamedSubject });

        // 252: the subject and the responsibility each have the one usage.
        await Assert.That(Named(keys, CliData.Subject, Annotations.SubjectName)).IsEquivalentTo(new[] { Annotations.Subject });
        await Assert.That(Named(keys, CliData.Responsibility, Annotations.ResponsibilityName)).IsEquivalentTo(new[] { Annotations.Responsibility });
        await Assert.That(keys.Where(key => Is(key, CliData.Usage) && PartsOf(key)[0] == Annotations.SubjectName)).IsEquivalentTo(new[] { Annotations.Usage });
        await Assert.That(keys.Where(key => Is(key, CliData.Usage) && PartsOf(key)[1] == Annotations.ResponsibilityName)).IsEquivalentTo(new[] { Annotations.Usage });

        // 253: one context of the name, its one execution, and both executions of the responsibility.
        await Assert.That(Named(keys, CliData.Context, Annotations.ContextName)).IsEquivalentTo(new[] { Annotations.Context });
        await Assert.That(keys.Where(key => Is(key, CliData.Execution) && PartsOf(key)[2] == Annotations.ContextName)).IsEquivalentTo(new[] { Annotations.Execution });
        await Assert.That(keys.Where(key => Is(key, CliData.Execution) && PartsOf(key)[1] == Annotations.ResponsibilityName)).IsEquivalentTo(new[] { Annotations.Execution, Annotations.OtherExecution });

        // 254: Parent has no usage, so its descendants are its two units.
        await Assert.That(keys.Where(key => AllAncestorsOf(key).Contains(Annotations.Parent))).IsEquivalentTo(Annotations.Units);
        await Assert.That(Annotations.Units.Count).IsEqualTo(2);

        // 255: the subject has two contexts, so the tree of responsibilities keeps them.
        await Assert.That(keys.Where(key => Is(key, CliData.Context) && PartsOf(key)[0] == Annotations.SubjectName)).IsEquivalentTo(new[] { Annotations.Context, Annotations.OtherContext });
    }

    // Each key and each generated part has a placeholder of its own, so the output models of the five cases do not change
    // from run to run.
    [Test]
    public async Task ThePlaceholders_NameEveryKeyAndEveryGeneratedPart_Once()
    {
        var placeholders = Annotations.Placeholders;
        var parts = Annotations.Keys.SelectMany(PartsOf).Distinct(StringComparer.Ordinal).ToArray();

        await Assert.That(placeholders.Values.Distinct(StringComparer.Ordinal).Count()).IsEqualTo(placeholders.Count);
        await Assert.That(Annotations.Keys.Except(placeholders.Values, StringComparer.Ordinal)).IsEmpty();
        await Assert.That(parts.Except(placeholders.Values, StringComparer.Ordinal)).IsEmpty();
        await Assert.That(placeholders.Count).IsEqualTo(Annotations.Keys.Count + parts.Length);
        await Assert.That(placeholders["common-name"]).IsEqualTo(Annotations.CommonName);
        await Assert.That(placeholders["unit-2"]).IsEqualTo(Annotations.Units[1]);

        // As the tests register them (AnnotationQueryTests.ReadQueries): Set refuses a name that is no placeholder name.
        var map = new PlaceholderMap();
        foreach (var (name, value) in placeholders)
        {
            map.Set(name, value);
        }

        await Assert.That(map.Values.Count).IsEqualTo(placeholders.Count);
    }

    private static QueryAnnotations Create(int seed)
    {
        return QueryAnnotations.Create(new CliData(new SeededData(seed, "Fixtures.AnnotationQueriesFixture/annotation-queries"), RunId));
    }

    private static bool Is(string key, string code)
    {
        return key.StartsWith($"{code}.", StringComparison.Ordinal);
    }

    private static string[] PartsOf(string key)
    {
        return key.Split('.')[1..];
    }

    // The keys of the type whose last part is the name.
    private static IEnumerable<string> Named(IEnumerable<string> keys, string code, string name)
    {
        return keys.Where(key => Is(key, code) && PartsOf(key)[^1] == name);
    }

    // The parents of a key in the hierarchy: a unit below its responsibility, a context below its subject, a usage below
    // its subject and its responsibility, an execution below its usage and its context.
    private static IEnumerable<string> AncestorsOf(string key)
    {
        var parts = PartsOf(key);
        return key[..key.IndexOf('.', StringComparison.Ordinal)] switch
        {
            CliData.Unit => [$"{CliData.Responsibility}.{parts[0]}"],
            CliData.Context => [$"{CliData.Subject}.{parts[0]}"],
            CliData.Usage => [$"{CliData.Subject}.{parts[0]}", $"{CliData.Responsibility}.{parts[1]}"],
            CliData.Execution => [$"{CliData.Usage}.{parts[0]}.{parts[1]}", $"{CliData.Context}.{parts[0]}.{parts[2]}"],
            _ => [],
        };
    }

    private static HashSet<string> AllAncestorsOf(string key)
    {
        var all = new HashSet<string>(StringComparer.Ordinal);
        var next = new Queue<string>(AncestorsOf(key));
        while (next.TryDequeue(out var ancestor))
        {
            if (all.Add(ancestor))
            {
                foreach (var further in AncestorsOf(ancestor))
                {
                    next.Enqueue(further);
                }
            }
        }

        return all;
    }
}
