using System.Text.Json;

namespace _42.Platform.Exhibition.Director.Catalog;

// Reads the files of the catalog and checks every rule of them on the way. What it returns can be played as it is.
internal static class ScenarioReader
{
    private const string FileExtension = ".json";

    public static CatalogNode Parse(ScenarioFile file)
    {
        try
        {
            using var document = JsonDocument.Parse(file.Content);
            return new CatalogNode(file.Name, string.Empty, document.RootElement.Clone());
        }
        catch (JsonException exception)
        {
            throw new ScenarioCatalogException(file.Name, $"is not JSON: {exception.Message}");
        }
    }

    public static Scenario ReadScenario(ScenarioFile file)
    {
        var root = Parse(file);
        root.AllowOnly("id", "title", "teaser", "story", "level", "summary", "holdSeconds", "steps", "admin");

        var id = ReadId(root.Member("id"), file.Name);
        var level = root.Member("level");

        if (!ScenarioCatalog.Levels.Contains(level.Text(), StringComparer.Ordinal))
        {
            throw level.Fail($"must be one of {string.Join(", ", ScenarioCatalog.Levels)}.");
        }

        var steps = root.Member("steps");
        var read = steps.Items().Select(ReadStep).ToList();

        if (read.Count == 0)
        {
            throw steps.Fail("must have at least one step.");
        }

        var twice = read.GroupBy(step => step.Step.Id, StringComparer.Ordinal).FirstOrDefault(group => group.Count() > 1);

        if (twice is not null)
        {
            throw steps.Fail($"the step id '{twice.Key}' is there twice.");
        }

        RequireRefusedStepsAreCovered(steps, read);

        return new Scenario(
            id,
            root.Member("title").Text(),
            root.Member("teaser").Text(),
            root.Member("story").Text(),
            level.Text(),
            root.Member("summary").Text(),
            root.Member("holdSeconds").WholeNumber(1, ScenarioCatalog.MaxHoldSeconds),
            read.Select(step => step.Step).ToList(),
            root.Member("admin").Items().Select(ReadAdminLink).ToList());
    }

    public static IReadOnlyList<BaselineWrite> ReadBaseline(ScenarioFile file)
    {
        var root = Parse(file);
        root.AllowOnly("writes");

        var writes = new List<BaselineWrite>();

        foreach (var write in root.Member("writes").Items())
        {
            if (write.TryMember("restore", out var restore))
            {
                throw restore.Fail("the baseline is applied only, so a write of it has no restore.");
            }

            write.AllowOnly("kind", "key", "apply", "explain");

            var kind = WriteRules.ReadKind(write.Member("kind"));
            var apply = write.Member("apply");
            WriteRules.ReadTargets(apply, kind);

            writes.Add(new BaselineWrite(kind, WriteRules.ReadKey(write.Member("key")), apply.Element, write.Member("explain").Text()));
        }

        return writes;
    }

    public static IReadOnlyList<string> ReadOrder(ScenarioFile file)
    {
        var root = Parse(file);
        var ids = root.Texts();
        var twice = ids.GroupBy(id => id, StringComparer.Ordinal).FirstOrDefault(group => group.Count() > 1);

        return twice is null ? ids : throw root.Fail($"lists the scenario '{twice.Key}' twice.");
    }

    public static string GetId(string fileName)
    {
        return fileName.EndsWith(FileExtension, StringComparison.Ordinal) ? fileName[..^FileExtension.Length] : fileName;
    }

    // The id is the file name, so two scenarios never share one. It is also a segment of the SPA's route.
    private static string ReadId(CatalogNode node, string fileName)
    {
        var id = node.Text();
        var expected = GetId(fileName);

        if (!string.Equals(id, expected, StringComparison.Ordinal))
        {
            throw node.Fail($"must be the file name, '{expected}', not '{id}'.");
        }

        var words = id.Split('-');

        return words.All(word => word.Length > 0 && word.All(character => char.IsAsciiLetterLower(character) || char.IsAsciiDigit(character)))
            ? id
            : throw node.Fail("must be kebab-case: lower-case letters and digits, joined by single hyphens.");
    }

    private static ReadStepResult ReadStep(CatalogNode node)
    {
        node.AllowOnly("id", "title", "explain", "outcome", "write", "effects");

        var outcomeNode = node.Member("outcome");
        var outcomeText = outcomeNode.Text();

        if (!Enum.GetNames<StepOutcome>().Contains(outcomeText, StringComparer.Ordinal))
        {
            throw outcomeNode.Fail($"must be one of {string.Join(", ", Enum.GetNames<StepOutcome>())}.");
        }

        var outcome = Enum.Parse<StepOutcome>(outcomeText);
        var write = node.Member("write");
        write.AllowOnly("kind", "key", "apply", "restore");

        var kind = WriteRules.ReadKind(write.Member("kind"));
        var key = WriteRules.ReadKey(write.Member("key"));
        var apply = write.Member("apply");
        var targets = WriteRules.ReadTargets(apply, kind);
        JsonElement? restoreBody = null;

        if (outcome == StepOutcome.Refused)
        {
            if (write.TryMember("restore", out var unexpected))
            {
                throw unexpected.Fail("a Refused step stores nothing, so it has no restore.");
            }
        }
        else
        {
            var restore = write.Member("restore");
            WriteRules.RequireSameTargets(restore, targets, WriteRules.ReadTargets(restore, kind));
            restoreBody = restore.Element;
        }

        var step = new ScenarioStep(
            node.Member("id").Text(),
            node.Member("title").Text(),
            node.Member("explain").Text(),
            outcome,
            new ScenarioWrite(kind, key, apply.Element, restoreBody),
            node.Member("effects").Items().Select(ReadEffect).ToList());

        return new ReadStepResult(step, targets);
    }

    private static ScenarioEffect ReadEffect(CatalogNode node)
    {
        node.AllowOnly("app", "tenants", "baseline", "expect", "unchanged", "note");

        var app = node.Member("app");

        if (!ScenarioCatalog.Apps.Contains(app.Text(), StringComparer.Ordinal))
        {
            throw app.Fail($"must be one of {string.Join(", ", ScenarioCatalog.Apps)}.");
        }

        var tenantsNode = node.Member("tenants");
        var tenants = tenantsNode.Items().Select(WriteRules.ReadKey).ToList();

        if (tenants.Count == 0)
        {
            throw tenantsNode.Fail("must name at least one tenant.");
        }

        var baseline = node.Member("baseline");
        var expect = node.Member("expect");
        var before = baseline.MemberNames();

        if (before.Count == 0)
        {
            throw baseline.Fail("must name at least one path of the settings.");
        }

        if (!before.ToHashSet(StringComparer.Ordinal).SetEquals(expect.MemberNames()))
        {
            throw expect.Fail($"must have the same paths as baseline ({string.Join(", ", before)}).");
        }

        IReadOnlyList<string> unchanged = [];

        if (node.TryMember("unchanged", out var unchangedNode))
        {
            unchanged = unchangedNode.Items().Select(WriteRules.ReadKey).ToList();
            var both = unchanged.FirstOrDefault(key => tenants.Contains(key, StringComparer.Ordinal));

            if (both is not null)
            {
                throw unchangedNode.Fail($"'{both}' is a tenant of the effect, so it cannot be unchanged.");
            }
        }

        return new ScenarioEffect(app.Text(), tenants, baseline.Element, expect.Element, unchanged, node.Member("note").Text());
    }

    // The SPA puts the path behind {adminUrl}/{organization}/{project}/{view}/, so it stays inside the stage. The list
    // of versions is not paged, and the stage has many of them.
    private static ScenarioAdminLink ReadAdminLink(CatalogNode node)
    {
        node.AllowOnly("label", "path");

        var pathNode = node.Member("path");
        var path = pathNode.Text();
        var segments = path.Split('?')[0].Split('/');

        if (path.StartsWith('/') || path.Contains('\\', StringComparison.Ordinal) || path.Contains("://", StringComparison.Ordinal)
            || segments.Any(segment => segment is "" or "." or ".."))
        {
            throw pathNode.Fail("must be a path below the view of the admin UI, without a leading slash.");
        }

        if (segments.Contains("versions", StringComparer.OrdinalIgnoreCase))
        {
            throw pathNode.Fail("must not lead to the list of versions, which is not paged.");
        }

        return new ScenarioAdminLink(node.Member("label").Text(), path);
    }

    // A Refused step has no restore. If the platform takes its write after all (no schema in the view), the restore of
    // another step of the scenario must put the value back: the same kind, the same key, and every target of it.
    private static void RequireRefusedStepsAreCovered(CatalogNode steps, IReadOnlyList<ReadStepResult> read)
    {
        for (var index = 0; index < read.Count; index++)
        {
            var refused = read[index];

            if (refused.Step.Outcome != StepOutcome.Refused)
            {
                continue;
            }

            var covered = read.Any(other =>
                other.Step.Outcome == StepOutcome.Accepted
                && other.Step.Write.Kind == refused.Step.Write.Kind
                && string.Equals(other.Step.Write.Key, refused.Step.Write.Key, StringComparison.Ordinal)
                && refused.Targets.All(target => other.Targets.Contains(target, StringComparer.Ordinal)));

            if (!covered)
            {
                throw steps.Items()[index].Fail(
                    "a Refused step has no restore, so another step of the scenario must restore what it writes: the same kind, key and paths.");
            }
        }
    }

    private sealed record ReadStepResult(ScenarioStep Step, IReadOnlyList<string> Targets);
}
