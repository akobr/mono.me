using _42.Platform.Cli.AutomationTests.Access;
using _42.Platform.Cli.AutomationTests.Data;
using _42.Platform.Cli.AutomationTests.Running;
using _42.Testing.UI.Automation;
using _42.Testing.UI.Automation.Runtime.TUnit;

namespace _42.Platform.Cli.AutomationTests.Tests.Annotations;

// List and Query: sform storyteller (story, annotations) lists and pages the annotations of a view, and includes the
// inactive and deleted ones; its queries are in AnnotationQueryTests. The Reader cases read what an Editor created for
// them in a view of their own in Target:Project (a view exists by its data): the default view holds every annotation the
// runs ever created, more than a page, so a list there would show an arbitrary page of it.
[Area(Area.Annotations)]
public sealed class AnnotationListTests : CliTest
{
    // More than two pages of 1000 (the page of the API's lists), so the second page ends with a token too.
    private const int BulkCount = 2001;

    // The import of the bulk annotations: one job of about BulkCount writes.
    private static readonly TimeSpan BulkImportTimeout = TimeSpan.FromMinutes(25);

    // ANN-LST-01: storyteller (and story, annotations) lists the annotations of the view.
    // An Editor creates <rst> and its unit in a view of their own; as a Reader, sform storyteller, sform story and sform
    // annotations each list exactly those two keys under "# Annotations".
    [Test]
    [TestCase(235)]
    [UserRole(Role.Reader)]
    [Covers("storyteller")]
    [Covers("story")]
    [Covers("annotations")]
    public async Task Story_List_ShowsAnnotations()
    {
        var editor = await ArrangeInOwnViewAsync();
        var key = CliData.ResponsibilityKey();
        var unit = CliData.UnitKeyOf(key);
        await editor.Sform(InProject("story", "set", key)).ShouldSucceed();
        await editor.Sform(InProject("story", "set", unit)).ShouldSucceed();

        var number = 1;
        foreach (var command in new[] { "storyteller", "story", "annotations" })
        {
            await Step(number++, $"Run sform {command}");
            var list = (await Sform(InProject(command))).ShouldSucceed().ShouldHaveLine("# Annotations");
            await Assert.That(AnnotationOutput.Keys(list)).IsEquivalentTo(new[] { key, unit });
        }
    }

    // ANN-LST-07: -k continues a long list with the printed continuation token.
    // The Owner imports 2001 responsibilities into a disposable project (story import of a folder of empty annotation
    // files, a page of the API is 1000). story prints the first page and a token; story -k <token> the next page and a
    // second token; story --continuation-token <token 2> the page after that. The pages repeat no key, and with the
    // pages that may follow (story -k until no token is printed) they hold every imported key.
    [Test]
    [TestCase(256)]
    [UserRole(Role.Owner)]
    [DisposableProject]
    [Covers("story", "-k", "--continuation-token")]
    public async Task Story_ContinuationToken_NextPage()
    {
        await CreateDisposableProjectAsync();
        var stem = CliData.AnnotationPart();
        var keys = Enumerable.Range(1, BulkCount)
            .Select(index => CliData.AnnotationKey(CliData.Responsibility, $"{stem}-{index:D4}"))
            .ToList();
        foreach (var key in keys)
        {
            await WriteFileAsync($"bulk/{key}.json", "{}");
        }

        (await Sform(
            new SformRunOptions { Timeout = BulkImportTimeout, Label = $"import {BulkCount} responsibilities" },
            InProject("story", "import", "bulk", "--timeout", "20")))
            .ShouldSucceed();

        await Step(1, "Run sform story");
        var first = (await Sform(InProject("story"))).ShouldSucceed();
        var token = AnnotationOutput.ContinuationToken(first) ?? throw first.Fail($"printed no continuation token for a view of {BulkCount} annotations");

        await Step(2, "Run sform story -k with the token");
        var second = (await Sform(InProject("story", "-k", token))).ShouldSucceed();
        var secondToken = AnnotationOutput.ContinuationToken(second) ?? throw second.Fail($"printed no continuation token on the second page of {BulkCount} annotations");
        await Assert.That(secondToken).IsNotEqualTo(token);

        await Step(3, "Run sform story --continuation-token with the second token");
        var third = (await Sform(InProject("story", "--continuation-token", secondToken))).ShouldSucceed();

        var pages = new List<IReadOnlyList<string>> { AnnotationOutput.Keys(first), AnnotationOutput.Keys(second), AnnotationOutput.Keys(third) };
        var next = AnnotationOutput.ContinuationToken(third);
        for (var page = 0; next is not null && page < 20; page++)
        {
            var more = (await Sform(InProject("story", "-k", next))).ShouldSucceed();
            pages.Add(AnnotationOutput.Keys(more));
            next = AnnotationOutput.ContinuationToken(more);
        }

        var listed = pages.SelectMany(keysOfPage => keysOfPage).ToList();
        await Assert.That(listed.Count).IsEqualTo(listed.Distinct(StringComparer.Ordinal).Count());
        await Assert.That(listed).IsEquivalentTo(keys);
    }

    // ANN-LST-08: -i, --deleted and -a include inactive, deleted, or all annotations.
    // An Editor creates an active, a disabled ("IsDisabled": true through story set -i), a scheduled ("ValidFrom" in
    // 2099) and a deleted responsibility. As a Reader, story lists only the active one; story -i and --inactive add the
    // disabled and the scheduled one, marked [disabled] and [scheduled]; story --deleted adds only the deleted one, marked
    // [deleted]; story -a and --all list all four.
    [Test]
    [TestCase(257)]
    [UserRole(Role.Reader)]
    [Covers("story", "-i", "--inactive", "--deleted", "-a", "--all")]
    public async Task Story_IncludeInactiveDeletedAll()
    {
        var editor = await ArrangeInOwnViewAsync();
        var active = CliData.ResponsibilityKey();
        var disabled = CliData.ResponsibilityKey();
        var scheduled = CliData.ResponsibilityKey();
        var deleted = CliData.ResponsibilityKey();
        await WriteFileAsync("disabled.json", """{ "IsDisabled": true }""");
        await WriteFileAsync("scheduled.json", """{ "ValidFrom": "2099-01-01T00:00:00+00:00" }""");
        await editor.Sform(InProject("story", "set", active)).ShouldSucceed();
        await editor.Sform(InProject("story", "set", disabled, "-i", "disabled.json")).ShouldSucceed();
        await editor.Sform(InProject("story", "set", scheduled, "-i", "scheduled.json")).ShouldSucceed();
        await editor.Sform(InProject("story", "set", deleted)).ShouldSucceed();
        await editor.Sform(InProject("story", "delete", deleted)).ShouldSucceed();

        await Step(1, "Run sform story");
        var plain = (await Sform(InProject("story"))).ShouldSucceed();
        await Assert.That(AnnotationOutput.Keys(plain)).IsEquivalentTo(new[] { active });

        var number = 2;
        foreach (var option in new[] { "-i", "--inactive" })
        {
            await Step(number++, $"Run sform story {option}");
            var inactive = (await Sform(InProject("story", option)))
                .ShouldSucceed()
                .ShouldContain($"{disabled} [disabled]")
                .ShouldContain($"{scheduled} [scheduled]");
            await Assert.That(AnnotationOutput.Keys(inactive)).IsEquivalentTo(new[] { active, disabled, scheduled });
        }

        await Step(4, "Run sform story --deleted");
        var withDeleted = (await Sform(InProject("story", "--deleted"))).ShouldSucceed().ShouldContain($"{deleted} [deleted]");
        await Assert.That(AnnotationOutput.Keys(withDeleted)).IsEquivalentTo(new[] { active, deleted });

        number = 5;
        foreach (var option in new[] { "-a", "--all" })
        {
            await Step(number++, $"Run sform story {option}");
            var all = (await Sform(InProject("story", option)))
                .ShouldSucceed()
                .ShouldContain($"{disabled} [disabled]")
                .ShouldContain($"{scheduled} [scheduled]")
                .ShouldContain($"{deleted} [deleted]");
            await Assert.That(AnnotationOutput.Keys(all)).IsEquivalentTo(new[] { active, disabled, scheduled, deleted });
        }
    }

    // The Editor who creates the data of a Reader's case, and a view of their own in the acting project for it.
    private async Task<SformActor> ArrangeInOwnViewAsync()
    {
        var editor = await ArrangeAsEditorAsync();
        UseProject(ProjectKey, CliData.ViewName());
        return editor;
    }
}
