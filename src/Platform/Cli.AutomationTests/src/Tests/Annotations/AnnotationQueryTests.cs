using _42.Platform.Cli.AutomationTests.Access;
using _42.Platform.Cli.AutomationTests.Data;
using _42.Platform.Cli.AutomationTests.Running;
using _42.Testing.UI.Automation;
using _42.Testing.UI.Automation.Runtime.TUnit;

namespace _42.Platform.Cli.AutomationTests.Tests.Annotations;

// List and Query: the queries of sform story (-r and -s by name, -u, -c, -e, -d, -t and -b) over the annotations an
// Editor created for them in a view of their own in Target:Project (a view exists by its data): the default view holds
// every annotation the runs ever created, so a query there would match the names of other runs.
[Area(Area.Annotations)]
public sealed class AnnotationQueryTests : CliTest
{
    // ANN-LST-02: -r and -s query responsibilities and subjects by name.
    // An Editor creates rst.<name> and sbt.<name> (the common name part) and a responsibility and a subject of another
    // name; as a Reader, story -r <name> and --responsibilities <name> list only rst.<name> under "# Responsibilities",
    // story -s <name> and --subjects <name> only sbt.<name> under "# Subjects".
    [Test]
    [TestCase(251)]
    [UserRole(Role.Reader)]
    [Covers("story", "-r", "--responsibilities", "-s", "--subjects")]
    public async Task Story_QueryByName_Filters()
    {
        var editor = await ArrangeInOwnViewAsync();
        var name = CliData.AnnotationPart();
        var other = CliData.AnnotationPart();
        var responsibility = CliData.AnnotationKey(CliData.Responsibility, name);
        var subject = CliData.AnnotationKey(CliData.Subject, name);
        foreach (var key in new[] { responsibility, subject, CliData.AnnotationKey(CliData.Responsibility, other), CliData.AnnotationKey(CliData.Subject, other) })
        {
            await editor.Sform(InProject("story", "set", key)).ShouldSucceed();
        }

        var number = 1;
        foreach (var option in new[] { "-r", "--responsibilities" })
        {
            await Step(number++, $"Run sform story {option} with the name");
            var query = (await Sform(InProject("story", option, name))).ShouldSucceed();
            await Assert.That(AnnotationOutput.Section(query, "Responsibilities")).IsEquivalentTo(new[] { responsibility });
            await Assert.That(AnnotationOutput.Keys(query)).IsEquivalentTo(new[] { responsibility });
        }

        foreach (var option in new[] { "-s", "--subjects" })
        {
            await Step(number++, $"Run sform story {option} with the name");
            var query = (await Sform(InProject("story", option, name))).ShouldSucceed();
            await Assert.That(AnnotationOutput.Section(query, "Subjects")).IsEquivalentTo(new[] { subject });
            await Assert.That(AnnotationOutput.Keys(query)).IsEquivalentTo(new[] { subject });
        }
    }

    // ANN-LST-03: -u adds the usages of the queried responsibilities or subjects.
    // An Editor creates the usage usg.<s>.<r> below sbt.<s> and rst.<r>, and another usage of other names; as a Reader,
    // story -s <s> -u lists sbt.<s> under "# Subjects" and only usg.<s>.<r> under "# Usages", and story -r <r> --usages
    // lists rst.<r> under "# Responsibilities" and the same usage under "# Usages".
    [Test]
    [TestCase(252)]
    [UserRole(Role.Reader)]
    [Covers("story", "-u", "--usages")]
    public async Task Story_Usages_Combined()
    {
        var editor = await ArrangeInOwnViewAsync();
        var subjectName = CliData.AnnotationPart();
        var responsibilityName = CliData.AnnotationPart();
        var otherSubjectName = CliData.AnnotationPart();
        var otherResponsibilityName = CliData.AnnotationPart();
        var subject = CliData.AnnotationKey(CliData.Subject, subjectName);
        var responsibility = CliData.AnnotationKey(CliData.Responsibility, responsibilityName);
        var usage = CliData.AnnotationKey(CliData.Usage, subjectName, responsibilityName);
        var keys = new[]
        {
            subject,
            responsibility,
            usage,
            CliData.AnnotationKey(CliData.Subject, otherSubjectName),
            CliData.AnnotationKey(CliData.Responsibility, otherResponsibilityName),
            CliData.AnnotationKey(CliData.Usage, otherSubjectName, otherResponsibilityName),
        };
        foreach (var key in keys)
        {
            await editor.Sform(InProject("story", "set", key)).ShouldSucceed();
        }

        await Step(1, "Run sform story -s with the subject's name -u");
        var bySubject = (await Sform(InProject("story", "-s", subjectName, "-u"))).ShouldSucceed();
        await Assert.That(AnnotationOutput.Section(bySubject, "Subjects")).IsEquivalentTo(new[] { subject });
        await Assert.That(AnnotationOutput.Section(bySubject, "Usages")).IsEquivalentTo(new[] { usage });

        await Step(2, "Run sform story -r with the responsibility's name --usages");
        var byResponsibility = (await Sform(InProject("story", "-r", responsibilityName, "--usages"))).ShouldSucceed();
        await Assert.That(AnnotationOutput.Section(byResponsibility, "Responsibilities")).IsEquivalentTo(new[] { responsibility });
        await Assert.That(AnnotationOutput.Section(byResponsibility, "Usages")).IsEquivalentTo(new[] { usage });
    }

    // ANN-LST-04: -c queries contexts, and -e adds executions.
    // An Editor creates the contexts cnt.<s>.<c> and cnt.<s>.<c2> and their executions exe.<s>.<r>.<c> and
    // exe.<s>.<r>.<c2> (with the subject, the responsibility and the usage above them); as a Reader, story -c <c> lists
    // only cnt.<s>.<c>; story --contexts <c> -e lists it under "# Contexts" and then its execution only under
    // "# Executions"; story -r <r> --executions lists rst.<r> and both executions.
    [Test]
    [TestCase(253)]
    [UserRole(Role.Reader)]
    [Covers("story", "-c", "--contexts", "-e", "--executions")]
    public async Task Story_ContextsAndExecutions()
    {
        var editor = await ArrangeInOwnViewAsync();
        var tree = await ArrangeExecutionsAsync(editor);

        await Step(1, "Run sform story -c with the context's name");
        var contexts = (await Sform(InProject("story", "-c", tree.ContextName))).ShouldSucceed();
        await Assert.That(AnnotationOutput.Section(contexts, "Contexts")).IsEquivalentTo(new[] { tree.Context });
        await Assert.That(AnnotationOutput.Keys(contexts)).IsEquivalentTo(new[] { tree.Context });

        await Step(2, "Run sform story --contexts with the context's name -e");
        var withExecutions = (await Sform(InProject("story", "--contexts", tree.ContextName, "-e"))).ShouldSucceed();
        await Assert.That(AnnotationOutput.Section(withExecutions, "Contexts")).IsEquivalentTo(new[] { tree.Context });
        await Assert.That(AnnotationOutput.Section(withExecutions, "Executions")).IsEquivalentTo(new[] { tree.Execution });
        await Assert.That(AnnotationOutput.IndexOfLine(withExecutions.Lines, "# Contexts"))
            .IsLessThan(AnnotationOutput.IndexOfLine(withExecutions.Lines, "# Executions"));

        await Step(3, "Run sform story -r with the responsibility's name --executions");
        var byResponsibility = (await Sform(InProject("story", "-r", tree.ResponsibilityName, "--executions"))).ShouldSucceed();
        await Assert.That(AnnotationOutput.Section(byResponsibility, "Responsibilities")).IsEquivalentTo(new[] { tree.Responsibility });
        await Assert.That(AnnotationOutput.Section(byResponsibility, "Executions")).IsEquivalentTo(new[] { tree.Execution, tree.OtherExecution });
    }

    // ANN-LST-05: -d lists the descendants of one annotation.
    // An Editor creates <rst> with two units and another responsibility with a unit; as a Reader, story -d <rst> and
    // story --descendants <rst> list the two units of <rst> under "# All descendants", and nothing else.
    [Test]
    [TestCase(254)]
    [UserRole(Role.Reader)]
    [Covers("story", "-d", "--descendants")]
    public async Task Story_Descendants_Listed()
    {
        var editor = await ArrangeInOwnViewAsync();
        var key = CliData.ResponsibilityKey();
        var units = new[] { CliData.UnitKeyOf(key), CliData.UnitKeyOf(key) };
        var other = CliData.ResponsibilityKey();
        foreach (var annotation in new[] { key, units[0], units[1], other, CliData.UnitKeyOf(other) })
        {
            await editor.Sform(InProject("story", "set", annotation)).ShouldSucceed();
        }

        var number = 1;
        foreach (var option in new[] { "-d", "--descendants" })
        {
            await Step(number++, $"Run sform story {option} with the responsibility");
            var descendants = (await Sform(InProject("story", option, key))).ShouldSucceed();
            await Assert.That(AnnotationOutput.Section(descendants, "All descendants")).IsEquivalentTo(units);
            await Assert.That(AnnotationOutput.Keys(descendants)).IsEquivalentTo(units);
        }
    }

    // ANN-LST-06: -t renders a tree by subjects, and -b picks the tree's root type.
    // An Editor creates sbt.<s>, rst.<r>, their usage, the contexts <c1> and <c2> of <s> and the executions of <r> in
    // both. As a Reader, story -t, story --tree -b sbt and story -t --tree-root subject print "Tree of subjects" with
    // <s> [subject], below it the contexts and below each context <r> [responsibility]; story -t --tree-root rst,
    // story -t -b responsibility and story -b rst (-b implies -t) print "Tree of responsibilities" with <r>
    // [responsibility], below it <s> [subject] and below that both contexts (two, so the tree keeps them: a subject with
    // a single context is shown without it). story -t -b context ends with exit 2, the accepted values on stderr, and no
    // tree.
    [Test]
    [TestCase(255)]
    [UserRole(Role.Reader)]
    [Covers("story", "-t", "--tree", "-b", "--tree-root", "--tree-root=sbt", "--tree-root=subject", "--tree-root=rst", "--tree-root=responsibility")]
    public async Task Story_Tree_Rendered()
    {
        var editor = await ArrangeInOwnViewAsync();
        var tree = await ArrangeExecutionsAsync(editor);
        var subjectNode = $"{tree.SubjectName} [subject]";
        var responsibilityNode = $"{tree.ResponsibilityName} [responsibility]";
        var contextNode = $"{tree.ContextName} [context]";
        var otherContextNode = $"{tree.OtherContextName} [context]";

        var number = 1;
        foreach (var arguments in new[] { new[] { "story", "-t" }, new[] { "story", "--tree", "-b", "sbt" }, new[] { "story", "-t", "--tree-root", "subject" } })
        {
            await Step(number++, $"Run sform {string.Join(' ', arguments)}");
            var subjects = (await Sform(InProject(arguments))).ShouldSucceed().ShouldContain("Tree of subjects").ShouldNotContain("Tree of responsibilities");
            var lines = subjects.Lines;
            var subjectLine = AnnotationOutput.IndexOfLine(lines, subjectNode);
            var contextLine = AnnotationOutput.IndexOfLine(lines, contextNode);
            await Assert.That(subjectLine).IsGreaterThanOrEqualTo(0);
            await Assert.That(contextLine).IsGreaterThan(subjectLine);
            await Assert.That(AnnotationOutput.IndexOfLine(lines, responsibilityNode, contextLine + 1)).IsGreaterThan(contextLine);
            await Assert.That(AnnotationOutput.IndexOfLine(lines, otherContextNode)).IsGreaterThan(subjectLine);
        }

        foreach (var arguments in new[] { new[] { "story", "-t", "--tree-root", "rst" }, new[] { "story", "-t", "-b", "responsibility" }, new[] { "story", "-b", "rst" } })
        {
            await Step(number++, $"Run sform {string.Join(' ', arguments)}");
            var responsibilities = (await Sform(InProject(arguments))).ShouldSucceed().ShouldContain("Tree of responsibilities").ShouldNotContain("Tree of subjects");
            var lines = responsibilities.Lines;
            var responsibilityLine = AnnotationOutput.IndexOfLine(lines, responsibilityNode);
            var subjectLine = AnnotationOutput.IndexOfLine(lines, subjectNode);
            await Assert.That(responsibilityLine).IsGreaterThanOrEqualTo(0);
            await Assert.That(subjectLine).IsGreaterThan(responsibilityLine);
            await Assert.That(AnnotationOutput.IndexOfLine(lines, contextNode)).IsGreaterThan(subjectLine);
            await Assert.That(AnnotationOutput.IndexOfLine(lines, otherContextNode)).IsGreaterThan(subjectLine);
        }

        await Step(7, "Run sform story -t -b context");
        (await Sform(InProject("story", "-t", "-b", "context")))
            .ShouldExitWith(CliExit.WrongInput)
            .ShouldContain("Unknown tree root 'context'; use subject (sbt) or responsibility (rst).", SformStream.StdErr)
            .ShouldNotContain("Tree of");
    }

    // The Editor who creates the data of a Reader's case, and a view of their own in the acting project for it.
    private async Task<SformActor> ArrangeInOwnViewAsync()
    {
        var editor = await ArrangeAsEditorAsync();
        UseProject(ProjectKey, CliData.ViewName());
        return editor;
    }

    // sbt.<s>, rst.<r>, usg.<s>.<r>, the contexts cnt.<s>.<c> and cnt.<s>.<c2>, and the executions exe.<s>.<r>.<c> and
    // exe.<s>.<r>.<c2>, ancestors first.
    private async Task<ExecutionTree> ArrangeExecutionsAsync(SformActor editor)
    {
        var tree = new ExecutionTree(CliData.AnnotationPart(), CliData.AnnotationPart(), CliData.AnnotationPart(), CliData.AnnotationPart());
        foreach (var key in new[] { tree.Subject, tree.Responsibility, CliData.AnnotationKey(CliData.Usage, tree.SubjectName, tree.ResponsibilityName), tree.Context, tree.OtherContext, tree.Execution, tree.OtherExecution })
        {
            await editor.Sform(InProject("story", "set", key)).ShouldSucceed();
        }

        return tree;
    }

    private sealed record ExecutionTree(string SubjectName, string ResponsibilityName, string ContextName, string OtherContextName)
    {
        public string Subject => $"{CliData.Subject}.{SubjectName}";

        public string Responsibility => $"{CliData.Responsibility}.{ResponsibilityName}";

        public string Context => $"{CliData.Context}.{SubjectName}.{ContextName}";

        public string OtherContext => $"{CliData.Context}.{SubjectName}.{OtherContextName}";

        public string Execution => $"{CliData.Execution}.{SubjectName}.{ResponsibilityName}.{ContextName}";

        public string OtherExecution => $"{CliData.Execution}.{SubjectName}.{ResponsibilityName}.{OtherContextName}";
    }
}
